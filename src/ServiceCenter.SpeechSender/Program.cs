using System.Windows;
namespace ServiceCenter.SpeechSender;
public static class Program
{
    [STAThread]public static void Main(string[] args)
    {
        if(args is ["--managed"])
        {
            Environment.ExitCode=Task.Run(ManagedSession.Run).GetAwaiter().GetResult();return;
        }
        if(args.Length==2&&args[0]=="--verify")
        {
            try{Task.Run(async()=>
            {
                using var logging=Whisper.net.Logger.LogProvider.AddLogger((_,_)=>{});using var factory=RecognitionSession.OpenModel(System.IO.Path.Combine(AppContext.BaseDirectory,"models","ggml-tiny.bin"));using var processor=factory.CreateBuilder().WithLanguage("auto").WithThreads(4).WithNoContext().Build();
                using var audio=new NAudio.Wave.AudioFileReader(args[1]);if(audio.WaveFormat.SampleRate!=16000||audio.WaveFormat.Channels!=1)throw new System.IO.InvalidDataException("Verification fixture must be 16 kHz mono");var samples=new List<float>();var block=new float[16000];int read;while((read=audio.Read(block,0,block.Length))>0)samples.AddRange(block.Take(read));bool recognized=false;await foreach(var segment in processor.ProcessAsync(samples.ToArray()))recognized|=!string.IsNullOrWhiteSpace(segment.Text);if(!recognized)throw new System.IO.InvalidDataException("No text recognized from verification fixture");Console.WriteLine("PASS self-contained CPU model inference, no microphone or audio playback");
            }).GetAwaiter().GetResult();}catch(Exception error){Console.Error.WriteLine(error.Message);Environment.ExitCode=1;}return;
        }
        var app=new Application();app.Resources.MergedDictionaries.Add(new ResourceDictionary{Source=new Uri("/ServiceCenter.SpeechSender;component/DesignSystem.xaml",UriKind.Relative)});app.Resources.MergedDictionaries.Add(new ResourceDictionary{Source=new Uri("/ServiceCenter.SpeechSender;component/ScrollStyles.xaml",UriKind.Relative)});app.Run(new SenderWindow(args is ["--model",var path]?path:null));
    }
}
