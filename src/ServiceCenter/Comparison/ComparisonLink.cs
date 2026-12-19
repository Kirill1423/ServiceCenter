// SPDX-License-Identifier: GPL-3.0-only
using System.Buffers.Binary;
using System.IO;
using System.Net;
using System.Net.Security;
using System.Net.Sockets;
using System.Security.Authentication;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text.Json;
using ServiceCenter.Speech;

namespace ServiceCenter.Comparison;

// A separate, explicitly negotiated session carries materials. No remote paths or projector commands.
public static class ComparisonLink
{
    const string Prefix="SCCP1-";
    const int MaxFrame=28*1024*1024;
    internal sealed record Request(string Key,int Index,int[]? Counts,int[][]? Positions,bool Probe=false,Guid SelectionId=default,bool Transfer=false,bool Plans=false);
    internal static string Code(SpeechPairing pairing)=>Prefix+pairing.Encode()[6..];
    internal static SpeechPairing Parse(string code)
    {
        code=code.Trim();
        if(!code.StartsWith(Prefix,StringComparison.Ordinal))throw new InvalidDataException("Проверьте код сравнения / Перевірте код порівняння.");
        return SpeechPairing.Parse("SCSP1-"+code[Prefix.Length..]);
    }
    internal static async Task Send<T>(Stream stream,T value,CancellationToken token)
    {
        var bytes=JsonSerializer.SerializeToUtf8Bytes(value);
        if(bytes.Length>MaxFrame)throw new InvalidDataException("Выберите меньше песен / Оберіть менше пісень.");
        var header=new byte[4];BinaryPrimitives.WriteInt32BigEndian(header,bytes.Length);
        await stream.WriteAsync(header,token);await stream.WriteAsync(bytes,token);
    }
    internal static async Task<T> Receive<T>(Stream stream,int max,CancellationToken token)
    {
        var header=new byte[4];await stream.ReadExactlyAsync(header,token);
        int length=BinaryPrimitives.ReadInt32BigEndian(header);
        if(length<=0||length>max)throw new InvalidDataException("Недопустимый размер ответа.");
        var bytes=new byte[length];await stream.ReadExactlyAsync(bytes,token);
        return JsonSerializer.Deserialize<T>(bytes)??throw new InvalidDataException();
    }
    public static async Task<SharedSong[]> Fetch(string code,CancellationToken token,int index=-1,int[]? counts=null,int[][]? positions=null,bool probe=false,Guid selectionId=default)
    {
        var pairing=Parse(code);
        using var timeout=CancellationTokenSource.CreateLinkedTokenSource(token);
        timeout.CancelAfter(TimeSpan.FromSeconds(10));
        using var client=new TcpClient();
        await client.ConnectAsync(pairing.Host,pairing.Port,timeout.Token);
        using var tls=new SslStream(client.GetStream(),false,(_,cert,_,_)=>cert!=null&&
            SpeechProtocol.EqualSecret(Convert.ToHexString(SHA256.HashData(cert.GetRawCertData())),pairing.Fingerprint));
        await tls.AuthenticateAsClientAsync(new SslClientAuthenticationOptions{TargetHost="ServiceCenterCompare",
            EnabledSslProtocols=SslProtocols.Tls12|SslProtocols.Tls13},timeout.Token);
        await Send(tls,new Request(pairing.Key,index,counts,positions,probe,selectionId),timeout.Token);
        if(!probe)timeout.CancelAfter(TimeSpan.FromMinutes(3));
        var songs=await Receive<SharedSong[]>(tls,MaxFrame,timeout.Token);
        if(probe)return [];
        if(counts!=null){if(songs.Length!=0)throw new InvalidDataException();return songs;}
        if(songs.Length==0)throw new InvalidOperationException("На основном ПК выберите песни для сравнения / На основному ПК виберіть пісні для порівняння.");
        if(songs.Length>SongComparison.MaxSongs||index>=0&&songs.Length!=1)throw new InvalidDataException();
        foreach(var song in songs){if(song==null)throw new InvalidDataException();song.Validate();}
        return songs;
    }
}

public sealed class ComparisonHost:IAsyncDisposable
{
    readonly TcpListener listener;
    readonly X509Certificate2 cert;
    readonly CancellationTokenSource stop=new();
    readonly Task accept;
    readonly string key=Convert.ToHexString(RandomNumberGenerator.GetBytes(32));
    sealed record Batch(Guid Id,string[] Paths);
    volatile Batch selection=new(Guid.Empty,[]);
    public void SelectSongs(string[] files)
    {
        if(files.Length>SongComparison.MaxSongs)throw new ArgumentException(nameof(files));
        selection=new(Guid.NewGuid(),files.ToArray());
    }
    readonly string cache;
    public string Code{get;}
    public event Action<int[],int[][]?>? Report;
    public event Action? Requested;
    public ComparisonHost(IPAddress address,int port,string[] selected,string folder)
    {
        if(!SpeechPairing.LocalAddress(address)||selected.Length>SongComparison.MaxSongs)throw new ArgumentException();
        if(selected.Length>0)SelectSongs(selected);
        cache=folder;
        using var rsa=RSA.Create(2048);
        var request=new CertificateRequest("CN=ServiceCenterCompare",rsa,HashAlgorithmName.SHA256,RSASignaturePadding.Pkcs1);
        using var temporary=request.CreateSelfSigned(DateTimeOffset.UtcNow.AddMinutes(-5),DateTimeOffset.UtcNow.AddDays(2));
        byte[] pfx=temporary.Export(X509ContentType.Pfx);
        try{cert=X509CertificateLoader.LoadPkcs12(pfx,null,X509KeyStorageFlags.UserKeySet);}
        finally{CryptographicOperations.ZeroMemory(pfx);}
        listener=new(address,port);
        try{listener.Start(3);}catch{cert.Dispose();throw;}
        Code=ComparisonLink.Code(new(address.ToString(),((IPEndPoint)listener.LocalEndpoint).Port,key,cert.GetCertHashString(HashAlgorithmName.SHA256)));
        accept=Task.Run(Listen);
    }
    internal Func<Stream,bool,CancellationToken,Task>? ReceiveMaterials {get;set;}
    int transferring;
    async Task Listen()
    {
        var clients=new List<Task>();
        try
        {
            while(!stop.IsCancellationRequested)
            {
                var client=await listener.AcceptTcpClientAsync(stop.Token);
                clients.RemoveAll(task=>task.IsCompleted);
                if(client.Client.RemoteEndPoint is not IPEndPoint endpoint||!SpeechPairing.LocalAddress(endpoint.Address)||clients.Count>=4)
                {client.Dispose();continue;}
                clients.Add(Handle(client));
            }
        }
        catch(Exception ex)when(stop.IsCancellationRequested&&ex is SocketException or ObjectDisposedException or OperationCanceledException){}
        finally{await Task.WhenAll(clients);}
    }
    async Task Handle(TcpClient client)
    {
        using(client)
        try
        {
            using var tls=new SslStream(client.GetStream(),false);
            using var timer=CancellationTokenSource.CreateLinkedTokenSource(stop.Token);
            timer.CancelAfter(TimeSpan.FromSeconds(7));
            await tls.AuthenticateAsServerAsync(new SslServerAuthenticationOptions{ServerCertificate=cert,
                EnabledSslProtocols=SslProtocols.Tls12|SslProtocols.Tls13},timer.Token);
            var request=await ComparisonLink.Receive<ComparisonLink.Request>(tls,1_200_000,timer.Token);
            if(request.Key==null||!SpeechProtocol.EqualSecret(key,request.Key)||request.Index< -1)return;
            if(request.Transfer)
            {
                if(!request.Probe||ReceiveMaterials==null||Interlocked.CompareExchange(ref transferring,1,0)!=0)return;
                try
                {
                    await ComparisonLink.Send(tls,request.Plans?"materials/2":"materials/1",timer.Token);
                    await ReceiveMaterials(tls,request.Plans,stop.Token);
                }
                finally{Interlocked.Exchange(ref transferring,0);}
                return;
            }
            var batch=selection;
            var paths=batch.Paths;
            if(request.Probe||paths.Length==0)
            {
                await ComparisonLink.Send(tls,Array.Empty<SharedSong>(),timer.Token);
                return;
            }
            if(request.Index>=paths.Length||request.SelectionId!=Guid.Empty&&request.SelectionId!=batch.Id)return;
            timer.CancelAfter(TimeSpan.FromMinutes(3));
            if(request.Counts!=null)
            {
                if(request.Counts.Length!=paths.Length||request.Counts.Any(v=>v is < -2 or >4000))return;
                if(request.Positions is { } table&&(table.Length!=paths.Length||
                   table.Where((v,i)=>v==null||(v.Length!=2*Math.Clamp(request.Counts[i],0,100)&&v.Length!=4*Math.Clamp(request.Counts[i],0,100))||v.Any(n=>n is <0 or >2000)).Any()))return;
                Report?.Invoke(request.Counts,request.Positions);
                await ComparisonLink.Send(tls,Array.Empty<SharedSong>(),timer.Token);
                return;
            }
            Requested?.Invoke();
            var songs=await SongComparison.Snapshot(request.Index==-1?paths:[paths[request.Index]],cache,timer.Token);
            if(batch!=selection)return;
            for(int i=0;i<songs.Length;i++)songs[i]=songs[i] with{SelectionId=batch.Id};
            await ComparisonLink.Send(tls,songs,timer.Token);
        }
        catch(Exception ex)when(ex is SocketException or IOException or AuthenticationException or JsonException or InvalidDataException or OperationCanceledException or ObjectDisposedException or UnauthorizedAccessException or ArgumentException)
        {
            // A disconnected or invalid client never takes down other requests.
        }
    }
    public async ValueTask DisposeAsync()
    {
        if(stop.IsCancellationRequested)return;
        stop.Cancel();listener.Stop();
        try{await accept.ConfigureAwait(false);}finally{cert.Dispose();stop.Dispose();}
    }
}
