// SPDX-License-Identifier: GPL-3.0-only
using System.Diagnostics;
using System.IO;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.RegularExpressions;
using NAudio.Wave;
using ServiceCenter;
using ServiceCenter.Assistant;
using ServiceCenter.Comparison;
using ServiceCenter.SpeechSender;
using Whisper.net.Logger;

static class LiveTrial
{
    // Explicit developer run. The application itself never reads a real presentation in its model test.
    internal static async Task Run(string name,string[] paths)
    {
        if(!LocalModel.Candidate(name))throw new ArgumentException(nameof(name));
        using var timeout=new CancellationTokenSource(TimeSpan.FromMinutes(25));
        using var client=new HttpClient(new HttpClientHandler{UseProxy=false,AllowAutoRedirect=false,UseCookies=false})
            {BaseAddress=new Uri("http://127.0.0.1:11439/"),Timeout=TimeSpan.FromSeconds(115)};
        var model=new LocalModel(name,client);
        var card=ModelTrials.Card();
        var token=timeout.Token;
        var result=await ModelTrials.Run(model,card,n=>Console.WriteLine("single "+n+" "+DateTime.Now.ToString("HH:mm:ss")),token);
        Print(result,"solo");
        foreach(string file in paths)
        {
            var song=await SongComparison.Read(file,Path.GetTempPath(),token);
            if(song.Song.Issue!="")throw new InvalidDataException(song.Song.Issue);
            string original=song.Song.Slides.First(s=>s.Length is >15 and <1000&&Regex.IsMatch(s,@"\p{L}{5,}")).Trim().ReplaceLineEndings("\n");
            var word=Regex.Match(original,@"\p{L}{5,}");
            var typo=word.Value+"ъ";
            string sample=original.Remove(word.Index,word.Length).Insert(word.Index,typo);
            string instruction=$"Замени только «{typo}» на «{word.Value}». Не меняй больше ничего.";
            // Measure the model independently, even when the editor uses the literal fast path.
            string response=await model.Ask(SlideSuggestion.EditRequest(instruction,sample),token);
            string actual=response.ReplaceLineEndings("\n");
            if(SlideSuggestion.LiteralEdit(instruction,sample)!=original)throw new Exception("Literal edit changed a different part of the slide");
            if(actual!=original)
            {
                int position=actual.Zip(original).TakeWhile(pair=>pair.First==pair.Second).Count();
                if(position<Math.Min(original.Length,actual.Length))
                    Console.WriteLine($"First extra change at {position}: U+{(int)original[position]:X4} to U+{(int)actual[position]:X4}");
            }
            if(Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(file)))!=song.Digest)throw new IOException("Input changed");
            Console.WriteLine($"PPTX {song.Song.Slides.Length} slides, model exact={actual==original}, lines={response.Split('\n').Length==original.Split('\n').Length}, literal edit exact, source unchanged");
        }
        using var finish=CancellationTokenSource.CreateLinkedTokenSource(token);
        var ready=new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var speech=Task.Run(()=>Speech(ready,finish.Token));
        try
        {
            await Task.WhenAny(ready.Task,speech);
            if(speech.IsCompleted)await speech;
            await ready.Task.WaitAsync(token);
            var mixed=await ModelTrials.Run(model,card,n=>Console.WriteLine("mixed "+n+" "+DateTime.Now.ToString("HH:mm:ss")),token);
            Print(mixed,"whisper");
        }
        finally{finish.Cancel();await speech;}
    }
    static void Print(ModelReport r,string mode)
    {
        Console.WriteLine($"DRAFT {r.DraftSeconds:F2}s {r.Draft}");
        Console.WriteLine(JsonSerializer.Serialize(new{r.Name,mode,r.Start,r.Median,r.Score,r.Qualified,r.Ram,r.Vram,r.DraftSeconds,
            rows=r.Results.Select(x=>new{x.Passed,x.Seconds,x.Error,unexpected=x.Passed?null:x.Answer})}));
    }
    static async Task Speech(TaskCompletionSource ready,CancellationToken token)
    {
        using var logging=LogProvider.AddLogger((_,_)=>{});
        using var factory=RecognitionSession.OpenModel(Path.GetFullPath("tools/speech-models/ggml-tiny.bin"));
        using var processor=factory.CreateBuilder().WithLanguage("auto").WithThreads(4).WithNoContext().Build();
        using var audio=new AudioFileReader("artifacts/speech-test-jfk.wav");
        var samples=new float[audio.Length/sizeof(float)];int read=audio.Read(samples,0,samples.Length);
        if(read!=samples.Length||audio.WaveFormat.SampleRate!=16000||audio.WaveFormat.Channels!=1)throw new InvalidDataException();
        ready.SetResult();
        do
        {
            var watch=Stopwatch.StartNew();string text="";
            await foreach(var segment in processor.ProcessAsync(samples))text+=segment.Text;
            if(!text.Contains("country",StringComparison.OrdinalIgnoreCase))throw new Exception("Recognition failed");
            Console.WriteLine($"WHISPER {watch.Elapsed.TotalSeconds:F2}s / {samples.Length/16000d:F2}s");
        }while(!token.IsCancellationRequested);
    }
}
