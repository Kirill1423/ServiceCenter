using System.IO;
using System.Net;
using System.Net.Security;
using System.Net.Sockets;
using System.Security.Authentication;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using ServiceCenter.Comparison;
using ServiceCenter.Speech;

namespace ServiceCenter.Assistant;

// Remote requests can only ask the selected model or use the explicitly shared journal.
public sealed class ModelRelay:IAsyncDisposable
{
    const string Prefix="SCAI1-";
    const SslProtocols Protocols=SslProtocols.Tls12|SslProtocols.Tls13;
    sealed record Request(string Key,Turn[] Turns,string? Image=null,JournalChange? Change=null);
    sealed record Answer(string Text,string? Error=null,bool Shared=false,JournalPage? Page=null,int Version=2);
    readonly JarvisJournal? journal;
    readonly string key=Convert.ToHexString(RandomNumberGenerator.GetBytes(32));
    readonly TcpListener listener;
    readonly X509Certificate2 cert;
    readonly CancellationTokenSource stop=new();
    readonly Task running;
    public string Code{get;}
    public ModelRelay(IPAddress address,int port,LocalModel model):this(address,port,model,null){}
    internal ModelRelay(IPAddress address,int port,LocalModel model,JarvisJournal? journal)
    {
        this.journal=journal;
        if(!SpeechPairing.LocalAddress(address))throw new ArgumentException(nameof(address));
        using var rsa=RSA.Create(2048);
        var csr=new CertificateRequest("CN=ServiceCenterAI",rsa,HashAlgorithmName.SHA256,RSASignaturePadding.Pkcs1);
        using var temporary=csr.CreateSelfSigned(DateTimeOffset.UtcNow.AddMinutes(-5),DateTimeOffset.UtcNow.AddDays(7));
        var bytes=temporary.Export(X509ContentType.Pfx);
        try{cert=X509CertificateLoader.LoadPkcs12(bytes,null,X509KeyStorageFlags.UserKeySet);}
        finally{CryptographicOperations.ZeroMemory(bytes);}
        listener=new(address,port);
        try{listener.Start(2);}catch{cert.Dispose();throw;}
        var pairing=new SpeechPairing(address.ToString(),((IPEndPoint)listener.LocalEndpoint).Port,key,cert.GetCertHashString(HashAlgorithmName.SHA256));
        Code=Prefix+pairing.Encode()[6..];
        running=Task.Run(()=>Serve(model));
    }
    async Task Serve(LocalModel model)
    {
        // A journal refresh must not wait for a long model response.
        await Task.WhenAll(Enumerable.Range(0,5).Select(_=>Worker(model)));
    }
    async Task Worker(LocalModel model)
    {
        while(!stop.IsCancellationRequested)
        {
            try
            {
                using var client=await listener.AcceptTcpClientAsync(stop.Token);
                if(client.Client.RemoteEndPoint is not IPEndPoint peer||!SpeechPairing.LocalAddress(peer.Address))continue;
                using var timer=CancellationTokenSource.CreateLinkedTokenSource(stop.Token);
                timer.CancelAfter(TimeSpan.FromSeconds(7));
                using var tls=new SslStream(client.GetStream());
                await tls.AuthenticateAsServerAsync(new SslServerAuthenticationOptions{ServerCertificate=cert,EnabledSslProtocols=Protocols},timer.Token);
                var request=await ComparisonLink.Receive<Request>(tls,1_500_000,timer.Token);
                if(request.Key==null||!SpeechProtocol.EqualSecret(key,request.Key))continue;
                timer.CancelAfter(TimeSpan.FromSeconds(120));
                Answer answer;
                try
                {
                    if(request.Change is {} change)
                    {
                        if(journal==null||request.Image!=null||request.Turns is not {Length:0})
                            throw new InvalidOperationException("Общая история недоступна / Спільна історія недоступна.");
                        var result=journal.Change(change);
                        answer=new("",Shared:true,Page:change.Kind=="read"?result:null);
                    }
                    else answer=new(await model.Chat(request.Turns,request.Image,timer.Token),Shared:journal!=null);
                }
                catch(Exception e)when(e is InvalidOperationException or IOException or InvalidDataException or CryptographicException or UnauthorizedAccessException){answer=new("",e.Message);}
                await ComparisonLink.Send(tls,answer,timer.Token);
            }
            catch(Exception ex)when(ex is OperationCanceledException or ObjectDisposedException or IOException or InvalidDataException
                or SocketException or AuthenticationException or System.Text.Json.JsonException or ArgumentException or KeyNotFoundException)
            {if(stop.IsCancellationRequested)return;}
        }
    }
    public static async Task<string> Ask(string code,Turn[] turns,CancellationToken token)
        =>await Chat(code,turns,null,token);
    internal static async Task<string> Chat(string code,Turn[] turns,string? image,CancellationToken token)
    {
        var reply=await Exchange(code,turns,image,null,token);
        return reply.Text is {Length:>0 and <=8192}?reply.Text:throw new InvalidDataException();
    }
    internal static async Task<(string Model,bool Shared)> Probe(string code,CancellationToken token)
    {
        var reply=await Exchange(code,[],null,null,token);
        if(!LocalModel.Valid(reply.Text))throw new InvalidDataException();
        return (reply.Text,reply.Shared);
    }
    internal static async Task<JournalPage?> Sync(string code,JournalChange change,CancellationToken token)
    {
        var answer=await Exchange(code,[],null,change,token);
        if(!answer.Shared)throw new InvalidOperationException("Общая история отключена / Спільна історія вимкнена.");
        return answer.Page;
    }
    static async Task<Answer> Exchange(string code,Turn[] turns,string? image,JournalChange? change,CancellationToken token)
    {
        code=code.Trim();
        if(!code.StartsWith(Prefix,StringComparison.Ordinal))throw new InvalidDataException("Введите код помощника / Введіть код помічника.");
        var pairing=SpeechPairing.Parse("SCSP1-"+code[Prefix.Length..]);
        using var timer=CancellationTokenSource.CreateLinkedTokenSource(token);
        timer.CancelAfter(TimeSpan.FromSeconds(8));
        using var client=new TcpClient();
        await client.ConnectAsync(pairing.Host,pairing.Port,timer.Token);
        using var tls=new SslStream(client.GetStream(),false,(_,cert,_,_)=>cert!=null&&
            SpeechProtocol.EqualSecret(Convert.ToHexString(SHA256.HashData(cert.GetRawCertData())),pairing.Fingerprint));
        await tls.AuthenticateAsClientAsync(new SslClientAuthenticationOptions{TargetHost="ServiceCenterAI",EnabledSslProtocols=Protocols},timer.Token);
        await ComparisonLink.Send(tls,new Request(pairing.Key,turns,image,change),timer.Token);
        timer.CancelAfter(TimeSpan.FromSeconds(125));
        var reply=await ComparisonLink.Receive<Answer>(tls,change==null?68000:1_600_000,timer.Token);
        if(reply.Error!=null)throw new IOException(reply.Error);
        return reply;
    }
    public async ValueTask DisposeAsync()
    {
        if(stop.IsCancellationRequested)return;
        stop.Cancel();listener.Stop();
        try{await running.ConfigureAwait(false);}finally{cert.Dispose();stop.Dispose();}
    }
}
