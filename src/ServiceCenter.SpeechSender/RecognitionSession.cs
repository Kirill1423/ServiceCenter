using System.Diagnostics;
using System.IO;
using System.Text;
using ServiceCenter.Speech;
using Whisper.net;
using Whisper.net.LibraryLoader;
using Whisper.net.Logger;

namespace ServiceCenter.SpeechSender;

public sealed class RecognitionSession
{
    AudioFeed? activeFeed;public double Level=>activeFeed?.Level??0;
    public event Action<string>? Status;
    internal event Action? Started;
    public event Action<double,double,long>? Metrics;
    public static WhisperFactory OpenModel(string path)
    {
        RuntimeOptions.RuntimeLibraryOrder=System.Runtime.Intrinsics.X86.Avx2.IsSupported&&System.Runtime.Intrinsics.X86.Fma.IsSupported?[RuntimeLibrary.Cpu,RuntimeLibrary.CpuNoAvx]:[RuntimeLibrary.CpuNoAvx];
        return WhisperFactory.FromPath(path,new WhisperFactoryOptions{UseGpu=false});
    }
    public async Task Run(SpeechPairing pairing,string model,string device,int channel,int threads,CancellationToken token)
    {
        using var logger=LogProvider.AddLogger((_,_)=>{});
        Status?.Invoke("Загрузка модели / Завантаження моделі…");using var factory=OpenModel(model);using var processor=factory.CreateBuilder().WithLanguage("auto").WithThreads(threads).WithNoContext().WithNoSpeechThreshold(.6f).Build();
        while(!token.IsCancellationRequested)
        {
            try{await Connected(processor,pairing,device,channel,token);}
            catch(Exception e)when(e is IOException or System.Net.Sockets.SocketException or System.Security.Authentication.AuthenticationException or OperationCanceledException)
            {if(token.IsCancellationRequested)break;Status?.Invoke("Связь потеряна. Повтор через 2 с / Зв’язок втрачено. Повтор за 2 с: "+e.Message);await Task.Delay(2000,token);}
        }
    }
    async Task Connected(WhisperProcessor processor,SpeechPairing pairing,string device,int channel,CancellationToken token)
    {
        await using var connection=new SpeechConnection();using var setup=CancellationTokenSource.CreateLinkedTokenSource(token);setup.CancelAfter(TimeSpan.FromSeconds(6));
        Status?.Invoke("Подключение к оператору / Підключення до оператора…");await connection.Connect(pairing,setup.Token);
        using var cancel=CancellationTokenSource.CreateLinkedTokenSource(token);using var audio=new AudioFeed(device,channel);activeFeed=audio;audio.Start();Started?.Invoke();Status?.Invoke("Распознавание RU/UK · только локально / Розпізнавання RU/UK · лише локально");
        var heartbeat=Heartbeat();var recognition=Recognize();Task winner=await Task.WhenAny(heartbeat,recognition,audio.Completion);
        cancel.Cancel();activeFeed=null;audio.Dispose();try{await Task.WhenAll(heartbeat,recognition);}catch(OperationCanceledException)when(cancel.IsCancellationRequested){}catch(IOException)when(cancel.IsCancellationRequested){}
        if(token.IsCancellationRequested)return;await winner;if(winner==audio.Completion)throw new InvalidOperationException("Аудиовход остановлен / Аудіовхід зупинено");
        async Task Heartbeat(){while(!cancel.IsCancellationRequested){await connection.Send("heartbeat","",cancel.Token);await Task.Delay(2000,cancel.Token);}}
        async Task Recognize()
        {
            await foreach(var chunk in audio.Chunks.Reader.ReadAllAsync(cancel.Token))
            {
                try
                {
                    if(chunk.Rms<.006){Metrics?.Invoke(audio.Level,0,audio.Dropped);continue;}
                    var timer=Stopwatch.StartNew();var text=new StringBuilder();await foreach(var segment in processor.ProcessAsync(chunk.Samples,cancel.Token)){text.Append(segment.Text);if(text.Length>SpeechProtocol.MaxText)break;}
                    string current=SpeechProtocol.CleanText(text.ToString()).Trim();if(current.Length>0)await connection.Send("text",current,cancel.Token);
                    Metrics?.Invoke(audio.Level,timer.Elapsed.TotalSeconds,audio.Dropped);
                }finally{Array.Clear(chunk.Samples);}
            }
        }
    }
}
