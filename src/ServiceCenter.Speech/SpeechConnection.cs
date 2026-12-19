using System.Net.Security;
using System.Net.Sockets;
using System.Security.Authentication;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;

namespace ServiceCenter.Speech;

public sealed class SpeechConnection:IAsyncDisposable
{
    readonly TcpClient client=new();readonly SemaphoreSlim write=new(1,1);SslStream? stream;long sequence;
    public async Task Connect(SpeechPairing pairing,CancellationToken token)
    {
        await client.ConnectAsync(pairing.Host,pairing.Port,token);
        stream=new(client.GetStream(),false,(_,cert,_,_)=>cert!=null&&SpeechProtocol.EqualSecret(Convert.ToHexString(SHA256.HashData(cert.GetRawCertData())),pairing.Fingerprint));
        await stream.AuthenticateAsClientAsync(new SslClientAuthenticationOptions{TargetHost="ServiceCenterSpeech",EnabledSslProtocols=SslProtocols.Tls12|SslProtocols.Tls13},token);
        await SpeechProtocol.Write(stream,new(1,"hello",Key:pairing.Key),token);var ready=await SpeechProtocol.Read(stream,token);if(ready.Kind!="ready")throw new IOException("Соединение не подтверждено / З’єднання не підтверджено");
    }
    public async Task Send(string kind,string text,CancellationToken token)
    {
        await write.WaitAsync(token);try{await SpeechProtocol.Write(stream??throw new IOException("Нет соединения / Немає з’єднання"),new(1,kind,++sequence,SpeechProtocol.CleanText(text)),token);}finally{write.Release();}
    }
    public ValueTask DisposeAsync(){client.Dispose();stream?.Dispose();write.Dispose();return ValueTask.CompletedTask;}
}
