// SPDX-License-Identifier: GPL-3.0-only
using System.IO;
using System.Net;
using System.Net.Security;
using System.Net.Sockets;
using System.Security.Authentication;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text.Json;
using ServiceCenter.Comparison;
using ServiceCenter.Speech;

namespace ServiceCenter.Computers;

// Only the host has the private certificate. Neither it nor the reconnect key goes into state.json.
internal sealed record ComputerPair(SpeechPairing Address,byte[]? Certificate,string Peer="",bool Model=false,bool Journal=false,bool Captions=false,bool RemoteMic=false)
{
    internal bool Primary=>Certificate!=null;
    internal bool Saved=>Peer.Length!=0;
    internal string Invitation=>!Saved&&Primary?"SCPC1-"+Address.Encode()[6..]:"";
    internal static string Secret()=>Convert.ToHexString(RandomNumberGenerator.GetBytes(32));
    internal static ComputerPair Invite(IPAddress ip,int port)
    {
        if(!SpeechPairing.LocalAddress(ip)||ip.AddressFamily!=AddressFamily.InterNetwork||port is <1024 or >65535)throw new ArgumentException();
        using var rsa=RSA.Create(2048);
        var request=new CertificateRequest("CN=ServiceCenterPair",rsa,HashAlgorithmName.SHA256,RSASignaturePadding.Pkcs1);
        using var cert=request.CreateSelfSigned(DateTimeOffset.UtcNow.AddMinutes(-5),DateTimeOffset.UtcNow.AddYears(10));
        return new(new(ip.ToString(),port,Secret(),cert.GetCertHashString(HashAlgorithmName.SHA256)),cert.Export(X509ContentType.Pfx));
    }
    internal static ComputerPair Join(string text)
    {
        text=text.Trim();
        if(!text.StartsWith("SCPC1-",StringComparison.Ordinal))throw new InvalidDataException();
        var address=SpeechPairing.Parse("SCSP1-"+text[6..]);
        if(IPAddress.Parse(address.Host).AddressFamily!=AddressFamily.InterNetwork||address.Port<1024)throw new InvalidDataException();
        return new(address,null);
    }
    internal void Save(string file)
    {
        if(!Saved)throw new InvalidOperationException();
        var bytes=JsonSerializer.SerializeToUtf8Bytes(this);
        var temp=file+"."+Guid.NewGuid().ToString("N");
        try
        {
            File.WriteAllBytes(temp,ProtectedData.Protect(bytes,null,DataProtectionScope.CurrentUser));
            File.Move(temp,file,true);
        }
        finally{CryptographicOperations.ZeroMemory(bytes);if(File.Exists(temp))File.Delete(temp);}
    }
    internal static ComputerPair Read(string file)
    {
        var bytes=ProtectedData.Unprotect(File.ReadAllBytes(file),null,DataProtectionScope.CurrentUser);
        try
        {
            var pair=JsonSerializer.Deserialize<ComputerPair>(bytes)??throw new InvalidDataException();
            if(!pair.Saved||pair.Address==null||pair.Address.Key?.Length!=64||pair.Address.Fingerprint?.Length!=64
                ||!pair.Address.Key.All(Uri.IsHexDigit)||!pair.Address.Fingerprint.All(Uri.IsHexDigit)
                ||pair.Address.Port is <1024 or >65535||!IPAddress.TryParse(pair.Address.Host,out var ip)
                ||ip.AddressFamily!=AddressFamily.InterNetwork||!SpeechPairing.LocalAddress(ip))throw new InvalidDataException();
            return pair;
        }
        finally{CryptographicOperations.ZeroMemory(bytes);}
    }
}

internal sealed record LinkReport(bool Model,bool Journal,bool UsingModel,bool Shared,bool Materials,int Ping,int Pong,bool ModelFailed,bool Observe=false,MachineLoad? Load=null);
internal enum ServiceAction { LoadModel=1, UnloadModel, StartSpeech, StopSpeech,
    Inventory, Engine, QwenSmall, QwenLarge, QwenLegacy, Speech, Base, Small, CancelInstall }
internal sealed record ServiceOrder(long Number,ServiceAction Action);
internal enum ServiceIssue { None, Busy, Permission, Model, Speech, MissingDevice, MissingPackage, SeparateWindow }
internal sealed record CatalogState(int Present,int Partial,bool Online,bool Locked,ServiceAction? Running,int Percent,bool Failed);
internal sealed record ServiceView(long Received,ServiceIssue Issue,bool ModelBusy,bool Loaded,bool SpeechBusy,bool Capturing,bool RemoteMic,bool Device,bool Captions,bool Model,CatalogState? Catalog);
internal sealed record ComputerFrame(string? Songs=null,string? Model=null,SubtitleSnapshot? Caption=null,bool Journal=false,LinkReport? Report=null,ServiceOrder? Order=null,ServiceView? View=null,PhoneOrder? PhoneCommand=null,PhoneView? Phone=null)
{
    internal void Validate(IPAddress peer,bool localPrimary)
    {
        void Check(string? value,string kind)
        {
            if(value==null)return;
            if(!value.StartsWith(kind,StringComparison.Ordinal)||!IPAddress.Parse(SpeechPairing.Parse("SCSP1-"+value[6..]).Host).Equals(peer))
                throw new InvalidDataException();
        }
        if(localPrimary?Songs!=null:Model!=null||Caption!=null||Journal)throw new InvalidDataException();
        if(localPrimary?Order!=null:View!=null)throw new InvalidDataException();
        if(Order is {} command&&(command.Number<=0||!Enum.IsDefined(command.Action)))throw new InvalidDataException();
        if(localPrimary?PhoneCommand!=null:Phone!=null)throw new InvalidDataException();
        if(PhoneCommand is {} cmd&&(cmd.Ticket==Guid.Empty||cmd.Stamp<0||cmd.Arg is not {Length:<=160}||!Enum.IsDefined(cmd.Action)))throw new InvalidDataException();
        if(Phone is {} phone&&(phone.Ticket==Guid.Empty||phone.Stamp<0||phone.Status is not {Length:<=1024}||phone.Result is not {Length:<=64005}))throw new InvalidDataException();
        Check(Songs,"SCCP1-");Check(Model,"SCAI1-");
        if(Caption!=null&&(Caption.State is not ("connected" or "waiting" or "paused" or "stopped")||
            Caption.Text==null||Caption.Text.Length>SpeechProtocol.MaxText))throw new InvalidDataException();
    }
}

// A single authenticated pairing. Short-lived service tickets never appear in the UI.
internal sealed class ComputerLink(ComputerPair initial,string name,Action<ComputerPair> persist)
{
    internal ComputerPair Pair{get;private set;}=initial;
    readonly DateTimeOffset expires=DateTimeOffset.UtcNow.AddMinutes(10);
    sealed record Hello(string Name,string Key,bool First,bool Short=false);
    internal Action<PairPrompt?>? Prompt{get;init;}
    internal Action<bool>? AwaitingConfirmation{get;init;}
    internal Action<string>? ShowCode{get;init;}
    internal bool LoopbackOnly{get;init;}
    async Task Approve(PairPrompt request,Socket socket,CancellationToken token)
    {
        if(Prompt==null)throw new AuthenticationException();
        Prompt(request);
        try
        {
            while(!request.Decision.IsCompleted)
            {
                await Task.WhenAny(request.Decision,Task.Delay(300,token));
                token.ThrowIfCancellationRequested();
                if(socket.Poll(0,SelectMode.SelectRead)&&socket.Available==0)throw new IOException();
            }
            if(!await request.Decision)throw new AuthenticationException();
        }
        finally{Prompt(null);}
    }
    static string Clean(string value)
    {
        var name=SpeechProtocol.CleanText(value??"").Trim();
        if(name.Length is 0 or >100)throw new InvalidDataException();
        return name;
    }
    static CancellationTokenSource Deadline(CancellationToken token,int seconds=10)
    {
        var result=CancellationTokenSource.CreateLinkedTokenSource(token);
        result.CancelAfter(TimeSpan.FromSeconds(seconds));return result;
    }
    async Task Authenticate(SslStream tls,X509Certificate2? cert,Socket socket,SpeechPairing addr,CancellationToken token)
    {
        using var timeout=Deadline(token);
        var ct=timeout.Token;
        bool first=!Pair.Saved;
        if(cert!=null)
        {
            await tls.AuthenticateAsServerAsync(new SslServerAuthenticationOptions{ServerCertificate=cert,EnabledSslProtocols=SslProtocols.Tls12|SslProtocols.Tls13,AllowTlsResume=!first},ct);
            var hello=await ComparisonLink.Receive<Hello>(tls,2048,ct);
            if(hello.First!=first||hello.Key==null||(first&&DateTimeOffset.UtcNow>=expires))throw new AuthenticationException();
            var peer=Clean(hello.Name);
            if(hello.Short)
            {
                if(!first||hello.Key!=""||Prompt==null)throw new AuthenticationException();
                var request=new PairPrompt(peer,PairPrompt.Digits(tls),false);
                timeout.CancelAfter(TimeSpan.FromMinutes(2));
                await ComparisonLink.Send(tls,new Hello(Clean(name),"",true,true),ct);
                await Approve(request,socket,ct);
                if(DateTimeOffset.UtcNow>=expires)throw new AuthenticationException();
                timeout.CancelAfter(45000);
                AwaitingConfirmation?.Invoke(true);
                try
                {
                    await ComparisonLink.Send(tls,new Hello(Clean(name),"",true,true),ct);
                    if(!await ComparisonLink.Receive<bool>(tls,16,ct)||DateTimeOffset.UtcNow>=expires)throw new AuthenticationException();
                }
                finally{AwaitingConfirmation?.Invoke(false);}
            }
            else if(!SpeechProtocol.EqualSecret(addr.Key,hello.Key))throw new AuthenticationException();
            if(first)
            {
                var next=Pair with{Address=addr with{Key=ComputerPair.Secret()},Peer=peer};
                persist(next);Pair=next;
            }
            await ComparisonLink.Send(tls,new Hello(Clean(name),first?Pair.Address.Key:"",first,hello.Short),ct);
        }
        else
        {
            bool quick=first&&addr.Key=="";
            await tls.AuthenticateAsClientAsync(new SslClientAuthenticationOptions{
                TargetHost=addr.Host,EnabledSslProtocols=quick?SslProtocols.Tls12:SslProtocols.Tls12|SslProtocols.Tls13,AllowTlsResume=!first,
                RemoteCertificateValidationCallback=(_,remote,_,_)=>remote!=null&&SpeechProtocol.EqualSecret(remote.GetCertHashString(HashAlgorithmName.SHA256),addr.Fingerprint)
            },ct);
            await ComparisonLink.Send(tls,new Hello(Clean(name),addr.Key,first,quick),ct);
            if(quick)
            {
                var question=await ComparisonLink.Receive<Hello>(tls,2048,ct);
                if(!question.Short||!question.First||question.Key!=""||ShowCode==null)throw new AuthenticationException();
                timeout.CancelAfter(TimeSpan.FromMinutes(2));
                ShowCode(PairPrompt.Digits(tls));
                try
                {
                    if(await ComparisonLink.Receive<Hello>(tls,2048,ct)!=question)throw new AuthenticationException();
                }
                finally{ShowCode("");}
                timeout.CancelAfter(45000);
                await Approve(new(Clean(question.Name),"",true),socket,ct);
                await ComparisonLink.Send(tls,true,ct);
            }
            var reply=await ComparisonLink.Receive<Hello>(tls,2048,ct);
            if(reply.First!=first||reply.Short!=quick)throw new AuthenticationException();
            if(first)
            {
                if(reply.Key?.Length!=64||!reply.Key.All(Uri.IsHexDigit))throw new InvalidDataException();
                var next=Pair with{Address=addr with{Key=reply.Key},Peer=Clean(reply.Name)};
                persist(next);Pair=next;
            }
        }
    }
    internal async Task Run(Func<IPAddress,CancellationToken,Task> begin,Func<ComputerFrame> offer,
        Func<ComputerFrame,CancellationToken,Task> receive,Func<Task> end,Action<bool> status,CancellationToken token)
    {
        using var cert=Pair.Certificate==null?null:X509CertificateLoader.LoadPkcs12(Pair.Certificate,null,X509KeyStorageFlags.UserKeySet);
        int misses=0;
        while(!token.IsCancellationRequested)
        {
            var addr=Pair.Address;
            var ip=IPAddress.Parse(addr.Host);
            if(cert!=null&&Pair.Saved)ip=ComputerDiscovery.Current(ip);
            using var listener=cert==null?null:new TcpListener(ip,addr.Port);
            using var broadcast=CancellationTokenSource.CreateLinkedTokenSource(token);
            if(listener!=null)
            {
                try{listener.Start(2);}
                catch(SocketException ex)when(Pair.Saved&&ex.SocketErrorCode==SocketError.AddressNotAvailable)
                {
                    // Windows can restore Wi-Fi or Ethernet after startup.
                    await Task.Delay(3000,token);continue;
                }
            }
            var responder=listener!=null?ComputerDiscovery.Advertise(ip,addr.Port,()=>Pair,broadcast.Token):Task.CompletedTask;
            try{await Connect(ip,addr,listener);}
            finally{broadcast.Cancel();await responder;}
        }
        async Task Connect(IPAddress ip,SpeechPairing addr,TcpListener? listener)
        {
            while(!token.IsCancellationRequested)
            {
                if(!Pair.Saved&&DateTimeOffset.UtcNow>=expires)throw new TimeoutException();
                if(listener!=null&&Pair.Saved&&!ComputerDiscovery.Current(ip).Equals(ip))return;
                if(listener==null&&Pair.Saved&&misses>=2)
                {
                    misses=0;
                    var found=await ComputerDiscovery.Find(Pair.Address,token,LoopbackOnly);
                    ip=IPAddress.Parse((found??Pair.Address).Host);
                }
                bool started=false;
                try
                {
                    using var wait=Deadline(token,5);
                    using var client=listener!=null?await listener.AcceptTcpClientAsync(wait.Token):new TcpClient(AddressFamily.InterNetwork);
                    if(listener==null)await client.ConnectAsync(ip,addr.Port,wait.Token);
                    client.NoDelay=true;
                    var peer=((IPEndPoint)client.Client.RemoteEndPoint!).Address;
                    if(!SpeechPairing.LocalAddress(peer))throw new AuthenticationException();
                    using var tls=new SslStream(client.GetStream(),false);
                    await Authenticate(tls,cert,client.Client,Pair.Address with{Host=ip.ToString()},token);
                    token.ThrowIfCancellationRequested();
                    if(ip.ToString()!=Pair.Address.Host)
                    {
                        var moved=Pair with{Address=Pair.Address with{Host=ip.ToString()}};
                        persist(moved);Pair=moved;
                    }
                    misses=0;
                    started=true;
                    await begin(((IPEndPoint)client.Client.LocalEndPoint!).Address,token);
                    status(true);
                    while(!token.IsCancellationRequested)
                    {
                        using var tick=Deadline(token,15);
                        await ComparisonLink.Send(tls,offer(),tick.Token);
                        var frame=await ComparisonLink.Receive<ComputerFrame>(tls,131072,tick.Token);
                        frame.Validate(peer,Pair.Primary);
                        await receive(frame,tick.Token);
                        await Task.Delay(450,token);
                    }
                }
                catch(Exception ex)when(ex is IOException or SocketException or OperationCanceledException or AuthenticationException or JsonException or InvalidDataException)
                {
                    if(!Pair.Primary&&!Pair.Saved&&!token.IsCancellationRequested)throw;
                    if(!started&&listener==null)misses++;
                }
                finally
                {
                    if(started){status(false);await end();}
                }
                if(listener==null)await Task.Delay(2200,token);
            }
        }
    }
}
