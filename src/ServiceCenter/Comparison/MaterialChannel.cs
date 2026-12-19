// SPDX-License-Identifier: GPL-3.0-only
using System.IO;
using System.Net.Security;
using System.Net.Sockets;
using System.Security.Authentication;
using System.Security.Cryptography;
using ServiceCenter.Speech;

namespace ServiceCenter.Comparison;

// A dedicated authenticated connection keeps long video transfers independent of comparison requests.
internal sealed class MaterialChannel(Stream stream,Func<string> inbox,Func<MaterialItem,Task<bool>> commit)
{
    sealed record Message(MaterialPacket? Item=null,Guid Receipt=default,bool Accepted=false,PlanPacket? Plan=null);
    internal bool SupportsPlans {get;init;}
    internal Func<ServicePlan,Task<bool>>? CommitPlan {get;set;}
    sealed record Pending(Guid Id,TaskCompletionSource<bool> Answer);
    readonly SemaphoreSlim writer=new(1,1),send=new(1,1);
    readonly CancellationTokenSource stop=new();
    volatile Pending? waiting;
    internal bool Connected=>!stop.IsCancellationRequested;
    internal void Close(){stop.Cancel();stream.Dispose();}
    internal static async Task<MaterialChannel> Connect(string code,Func<string> inbox,Func<MaterialItem,Task<bool>> commit,CancellationToken token)
    {
        var pairing=ComparisonLink.Parse(code);
        using var timeout=CancellationTokenSource.CreateLinkedTokenSource(token);
        timeout.CancelAfter(TimeSpan.FromSeconds(10));
        var client=new TcpClient();
        try
        {
            await client.ConnectAsync(pairing.Host,pairing.Port,timeout.Token);
            var tls=new SslStream(client.GetStream(),false,(_,cert,_,_)=>cert!=null&&
                SpeechProtocol.EqualSecret(Convert.ToHexString(SHA256.HashData(cert.GetRawCertData())),pairing.Fingerprint));
            await tls.AuthenticateAsClientAsync(new SslClientAuthenticationOptions{TargetHost="ServiceCenterCompare",
                EnabledSslProtocols=SslProtocols.Tls12|SslProtocols.Tls13},timeout.Token);
            await ComparisonLink.Send(tls,new ComparisonLink.Request(pairing.Key,-1,null,null,Probe:true,Transfer:true,Plans:true),timeout.Token);
            var version=await ComparisonLink.Receive<string>(tls,128,timeout.Token);
            if(version is not ("materials/1" or "materials/2"))throw new InvalidDataException();
            return new(tls,inbox,commit){SupportsPlans=version=="materials/2"};
        }
        catch{client.Dispose();throw;}
    }
    internal async Task Run(CancellationToken token)
    {
        using var lifetime=CancellationTokenSource.CreateLinkedTokenSource(token,stop.Token);
        var current=lifetime.Token;
        try
        {
            while(!current.IsCancellationRequested)
            {
                var message=await ComparisonLink.Receive<Message>(stream,2*1024*1024,current);
                if(message.Item==null&&message.Plan==null)
                {
                    if(waiting is not {} pending||message.Receipt!=pending.Id)throw new InvalidDataException();
                    pending.Answer.TrySetResult(message.Accepted);
                    continue;
                }
                if(message.Receipt!=Guid.Empty||message.Accepted)throw new InvalidDataException();
                bool accepted;
                Guid id;
                if(message.Plan is {} plan)
                {
                    if(!SupportsPlans||CommitPlan==null||message.Item!=null)throw new InvalidDataException();
                    id=plan.Id;
                    var received=await plan.Receive(stream,inbox(),current);
                    current.ThrowIfCancellationRequested();
                    accepted=await CommitPlan(received);
                }
                else
                {
                    id=message.Item!.Id;
                    var item=await message.Item.Receive(stream,inbox(),current);
                    current.ThrowIfCancellationRequested();
                    accepted=await commit(item);
                }
                await writer.WaitAsync(current);
                try{await ComparisonLink.Send(stream,new Message(null,id,accepted),current);}
                finally{writer.Release();}
            }
        }
        finally{Close();}
    }
    internal Task Send(MaterialItem item,CancellationToken token,IProgress<int>? progress=null)
        =>SendCore([item],null,token,progress);
    internal Task SendPlan(PlanDraft plan,CancellationToken token,IProgress<int>? progress=null)
    {
        if(!SupportsPlans||plan.Items.Length>512)throw new InvalidDataException("Проверьте версию и число материалов / Перевірте версію та кількість матеріалів");
        return SendCore(plan.Items,plan,token,progress);
    }
    async Task SendCore(MaterialItem[] items,PlanDraft? plan,CancellationToken token,IProgress<int>? progress)
    {
        using var lifetime=CancellationTokenSource.CreateLinkedTokenSource(token,stop.Token);
        var current=lifetime.Token;
        var files=new List<FileStream>();
        await send.WaitAsync(current);
        try
        {
            var packets=new List<MaterialPacket>();
            foreach(var item in items)
            {
                if(item.Kind is MaterialKind.Presentation or MaterialKind.Video or MaterialKind.Picture or MaterialKind.Pdf)
                {
                    var input=new FileStream(item.Source,FileMode.Open,FileAccess.Read,FileShare.Read,131072,true);
                    files.Add(input);
                    if(input.Length is <=0 or >MaterialPacket.MaxSize)throw new InvalidDataException("Размер файла / Розмір файлу · 1 Б – 8 ГБ");
                    string hash=Convert.ToHexString(await SHA256.HashDataAsync(input,current));input.Position=0;
                    packets.Add(MaterialPacket.Create(item,input.Length,hash));
                }
                else packets.Add(MaterialPacket.Create(item));
            }
            var bundle=plan==null?null:new PlanPacket(Guid.NewGuid(),plan.Name,plan.Steps,packets.ToArray());
            bundle?.Validate();
            var message=bundle==null?new Message(packets.Single()):new Message(Plan:bundle);
            if(System.Text.Json.JsonSerializer.SerializeToUtf8Bytes(message).Length>2*1024*1024)
                throw new InvalidDataException("Слишком много текста / Забагато тексту");
            var pending=new Pending(bundle?.Id??packets.Single().Id,new(TaskCreationOptions.RunContinuationsAsynchronously));
            waiting=pending;
            await writer.WaitAsync(current);
            bool accepted;
            try
            {
                try
                {
                    lifetime.CancelAfter(TimeSpan.FromSeconds(60));
                    await ComparisonLink.Send(stream,message,current);
                    long total=files.Sum(f=>f.Length),sent=0;
                    byte[] buffer=new byte[131072];int previous=-1;
                    foreach(var input in files)
                    {
                        while(input.Position<input.Length)
                        {
                            int n=await input.ReadAsync(buffer,current);
                            if(n==0)throw new EndOfStreamException();
                            await stream.WriteAsync(buffer.AsMemory(0,n),current);
                            lifetime.CancelAfter(TimeSpan.FromSeconds(60));
                            sent+=n;int percent=(int)(sent*100/total);
                            if(percent!=previous){progress?.Report(percent);previous=percent;}
                        }
                    }
                }
                finally{writer.Release();}
                lifetime.CancelAfter(TimeSpan.FromMinutes(3));
                accepted=await pending.Answer.Task.WaitAsync(current);
            }
            catch{Close();throw;}
            if(!accepted)throw new IOException("Второй компьютер не сохранил материал / Другий комп’ютер не зберіг матеріал");
        }
        finally
        {
            waiting=null;
            try{foreach(var file in files)await file.DisposeAsync();}
            finally{send.Release();}
        }
    }
}
