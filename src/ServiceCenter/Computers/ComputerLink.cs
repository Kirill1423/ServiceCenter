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
internal sealed record ComputerPair(SpeechPairing Address,byte[]? Certificate,string Peer="",bool Model=false,bool Journal=false,bool Captions=false)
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
            if(!pair.Saved||!SpeechPairing.LocalAddress(IPAddress.Parse(pair.Address.Host)))throw new InvalidDataException();
            return pair;
        }
        finally{CryptographicOperations.ZeroMemory(bytes);}
    }
}

internal sealed record ComputerFrame(string? Songs=null,string? Model=null,SubtitleSnapshot? Caption=null,bool Journal=false)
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
    sealed record Hello(string Name,string Key,bool First);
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
    async Task Authenticate(SslStream tls,X509Certificate2? cert,CancellationToken token)
    {
        using var timeout=Deadline(token);
        var ct=timeout.Token;
        var addr=Pair.Address;
        bool first=!Pair.Saved;
        if(cert!=null)
        {
            await tls.AuthenticateAsServerAsync(new SslServerAuthenticationOptions{ServerCertificate=cert,EnabledSslProtocols=SslProtocols.Tls12|SslProtocols.Tls13},ct);
            var hello=await ComparisonLink.Receive<Hello>(tls,2048,ct);
            if(hello.First!=first||hello.Key==null||!SpeechProtocol.EqualSecret(addr.Key,hello.Key)||(first&&DateTimeOffset.UtcNow>=expires))throw new AuthenticationException();
            var peer=Clean(hello.Name);
            if(first)
            {
                var next=Pair with{Address=addr with{Key=ComputerPair.Secret()},Peer=peer};
                persist(next);Pair=next;
            }
            await ComparisonLink.Send(tls,new Hello(Clean(name),first?Pair.Address.Key:"",first),ct);
        }
        else
        {
            await tls.AuthenticateAsClientAsync(new SslClientAuthenticationOptions{
                TargetHost=addr.Host,EnabledSslProtocols=SslProtocols.Tls12|SslProtocols.Tls13,
                RemoteCertificateValidationCallback=(_,remote,_,_)=>remote!=null&&SpeechProtocol.EqualSecret(remote.GetCertHashString(HashAlgorithmName.SHA256),addr.Fingerprint)
            },ct);
            await ComparisonLink.Send(tls,new Hello(Clean(name),addr.Key,first),ct);
            var reply=await ComparisonLink.Receive<Hello>(tls,2048,ct);
            if(reply.First!=first)throw new AuthenticationException();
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
        var addr=Pair.Address;
        var ip=IPAddress.Parse(addr.Host);
        using var cert=Pair.Certificate==null?null:X509CertificateLoader.LoadPkcs12(Pair.Certificate,null,X509KeyStorageFlags.UserKeySet);
        using var listener=cert==null?null:new TcpListener(ip,addr.Port);
        if(listener!=null)
        {
            while(true)
            {
                try{listener.Start(2);break;}
                catch(SocketException ex)when(Pair.Saved&&ex.SocketErrorCode==SocketError.AddressNotAvailable)
                {
                    // Windows can restore Wi-Fi or Ethernet after startup.
                    await Task.Delay(3000,token);
                }
            }
        }
        while(!token.IsCancellationRequested)
        {
            if(!Pair.Saved&&DateTimeOffset.UtcNow>=expires)throw new TimeoutException();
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
                await Authenticate(tls,cert,token);
                token.ThrowIfCancellationRequested();
                started=true;
                await begin(((IPEndPoint)client.Client.LocalEndPoint!).Address,token);
                status(true);
                while(!token.IsCancellationRequested)
                {
                    using var tick=Deadline(token,15);
                    await ComparisonLink.Send(tls,offer(),tick.Token);
                    var frame=await ComparisonLink.Receive<ComputerFrame>(tls,24576,tick.Token);
                    frame.Validate(peer,Pair.Primary);
                    await receive(frame,tick.Token);
                    await Task.Delay(450,token);
                }
            }
            catch(Exception ex)when(ex is IOException or SocketException or OperationCanceledException or AuthenticationException or JsonException or InvalidDataException)
            {
                if(!Pair.Primary&&!Pair.Saved&&!token.IsCancellationRequested)throw;
            }
            finally
            {
                if(started){status(false);await end();}
            }
            if(listener==null)await Task.Delay(2200,token);
        }
    }
}
