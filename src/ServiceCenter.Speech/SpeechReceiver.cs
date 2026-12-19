using System.Net;
using System.Net.Security;
using System.Net.Sockets;
using System.Security.Authentication;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;

namespace ServiceCenter.Speech;

public sealed class SpeechReceiver:IAsyncDisposable
{
    readonly CancellationTokenSource stop=new();readonly TcpListener listener;readonly X509Certificate2 certificate;readonly Task acceptTask;
    readonly object gate=new();readonly HashSet<Task> clients=new();readonly SemaphoreSlim slots=new(4,4);bool active,disposed;
    public SpeechPairing Pairing {get;}
    public string? LastConnectionError {get;private set;}
    public SubtitleBuffer Buffer {get;}=new();
    public SpeechReceiver(IPAddress address,int port)
    {
        if(!SpeechPairing.LocalAddress(address))throw new ArgumentException("Выберите адрес локальной сети / Оберіть адресу локальної мережі");
        using var key=RSA.Create(2048);var request=new CertificateRequest("CN=ServiceCenterSpeech",key,HashAlgorithmName.SHA256,RSASignaturePadding.Pkcs1);
        using(var temporary=request.CreateSelfSigned(DateTimeOffset.UtcNow.AddMinutes(-5),DateTimeOffset.UtcNow.AddDays(2)))
        {
            byte[] pfx=temporary.Export(X509ContentType.Pfx);
            try{certificate=X509CertificateLoader.LoadPkcs12(pfx,null,X509KeyStorageFlags.UserKeySet);}finally{CryptographicOperations.ZeroMemory(pfx);}
        }
        listener=new(address,port);try{listener.Start(4);}catch{certificate.Dispose();stop.Dispose();throw;}
        Pairing=new(address.ToString(),((IPEndPoint)listener.LocalEndpoint).Port,Convert.ToHexString(RandomNumberGenerator.GetBytes(32)),certificate.GetCertHashString(HashAlgorithmName.SHA256));Buffer.Set("","waiting");acceptTask=Task.Run(Accept);
    }
    async Task Accept()
    {
        try{while(!stop.IsCancellationRequested){var client=await listener.AcceptTcpClientAsync(stop.Token);if(!slots.Wait(0)){client.Dispose();continue;}var task=Serve(client);lock(gate)clients.Add(task);_ = task.ContinueWith(done=>{lock(gate)clients.Remove(done);},TaskScheduler.Default);}}
        catch(Exception e)when(e is OperationCanceledException or SocketException or ObjectDisposedException){}
    }
    async Task Serve(TcpClient client){try{await Handle(client);}finally{slots.Release();}}
    async Task Handle(TcpClient client)
    {
        bool owns=false;
        using(client)using(var tls=new SslStream(client.GetStream(),false))
        try
        {
            using var hello=CancellationTokenSource.CreateLinkedTokenSource(stop.Token);hello.CancelAfter(TimeSpan.FromSeconds(5));
            await tls.AuthenticateAsServerAsync(new SslServerAuthenticationOptions{ServerCertificate=certificate,EnabledSslProtocols=SslProtocols.Tls12|SslProtocols.Tls13,ClientCertificateRequired=false},hello.Token);
            var auth=await SpeechProtocol.Read(tls,hello.Token);if(auth.Kind!="hello"||!SpeechProtocol.EqualSecret(auth.Key,Pairing.Key))return;
            lock(gate){if(active)return;active=true;owns=true;}
            await SpeechProtocol.Write(tls,new(1,"ready"),hello.Token);Buffer.Set("","connected");long sequence=0;
            while(!stop.IsCancellationRequested)
            {
                using var timeout=CancellationTokenSource.CreateLinkedTokenSource(stop.Token);timeout.CancelAfter(TimeSpan.FromSeconds(12));
                var packet=await SpeechProtocol.Read(tls,timeout.Token);if(packet.Sequence<=sequence||packet.Kind is not ("text" or "heartbeat" or "stopped"))throw new InvalidDataException("Invalid speech sequence");sequence=packet.Sequence;
                if(packet.Kind=="text")Buffer.Set(packet.Text,"connected");else if(packet.Kind=="stopped")Buffer.Set("","paused");
            }
        }
        catch(Exception e)when(e is IOException or InvalidDataException or OperationCanceledException or AuthenticationException or System.Text.Json.JsonException or SocketException){if(!stop.IsCancellationRequested)LastConnectionError=e.Message;}
        finally{if(owns){lock(gate)active=false;Buffer.Set("",stop.IsCancellationRequested?"stopped":"waiting");}}
    }
    public async ValueTask DisposeAsync()
    {
        if(disposed)return;disposed=true;stop.Cancel();listener.Stop();await acceptTask;Task[] pending;lock(gate)pending=clients.ToArray();await Task.WhenAll(pending);Buffer.Set("","stopped");certificate.Dispose();stop.Dispose();slots.Dispose();
    }
}
