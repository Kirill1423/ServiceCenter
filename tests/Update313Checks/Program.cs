// SPDX-License-Identifier: GPL-3.0-only
using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Net;
using System.Net.Http;
using System.Net.Http.Json;
using System.Reflection;
using System.Security.Cryptography;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using ServiceCenter;
using ServiceCenter.Assistant;
using ServiceCenter.Components;
using ServiceCenter.Updates;

static class Program
{
    static readonly string root=Path.Combine(Path.GetTempPath(),"Components-"+Guid.NewGuid().ToString("N"));
    static void Check(bool value,string label)
    {
        if(!value)throw new Exception(label);
        Console.WriteLine("PASS "+label);
    }
    static IEnumerable<T> Find<T>(DependencyObject parent) where T:DependencyObject
    {
        if(parent is T value)yield return value;
        for(int i=0;i<VisualTreeHelper.GetChildrenCount(parent);i++)
            foreach(var child in Find<T>(VisualTreeHelper.GetChild(parent,i)))yield return child;
    }
    sealed class Handler(Func<HttpRequestMessage,HttpResponseMessage> handle):HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage req,CancellationToken token)=>Task.FromResult(handle(req));
    }
    static byte[] Archive(string path)
    {
        using var bytes=new MemoryStream();
        using(var zip=new ZipArchive(bytes,ZipArchiveMode.Create,true))
        using(var file=zip.CreateEntry(path).Open())file.Write([1,2,3]);
        return bytes.ToArray();
    }
    static async Task Files()
    {
        var token=CancellationToken.None;
        byte[] data=Archive("example.exe");
        long? start=null;bool ignoreRange=false;
        using var http=new HttpClient(new Handler(req=>{
            start=req.Headers.Range?.Ranges.Single().From;
            int offset=ignoreRange?0:(int)(start??0);
            var content=new ByteArrayContent(data[offset..]);
            if(offset>0)content.Headers.ContentRange=new(offset,data.Length-1,data.Length);
            return new(offset>0?HttpStatusCode.PartialContent:HttpStatusCode.OK){Content=content};
        }));
        var files=new ComponentFiles(Path.Combine(root,"managed"),http);
        Directory.CreateDirectory(files.Root);
        var item=new ComponentPackage("fixture","1","https://github.com/example",data.Length,Convert.ToHexString(SHA256.HashData(data)),"example.exe",1024);
        var progress=new Progress<TransferStatus>();
        File.WriteAllBytes(files.Part(item),data[..15]);
        await files.Install(item,progress,token);
        Check(start==15&&files.Version(item)=="1"&&files.Pending(item)==0,"Resume from verified range and extract");
        var bad=item with{Hash=new string('1',64)};
        try{await files.Install(bad,progress,token);throw new Exception("Unexpected bad hash");}catch(InvalidDataException){}
        Check(files.Version(item)=="1"&&files.Pending(bad)==0,"Corrupt download discarded without replacing working install");
        File.WriteAllBytes(files.Part(item),data[..12]);
        ignoreRange=true;
        await files.Install(item with{Version="2"},progress,token);
        Check(files.Version(item)=="2"&&start==12,"Server ignoring range restarts safely");
        using var cancel=new CancellationTokenSource();cancel.Cancel();
        File.WriteAllBytes(files.Part(item),data[..12]);
        try{await files.Install(item,progress,cancel.Token);throw new Exception("Cancel ignored");}catch(OperationCanceledException){}
        Check(files.Pending(item)==12&&files.Version(item)=="2","Cancel keeps partial and existing files");
        data=Archive("../outside.exe");
        var outside=item with{Hash=Convert.ToHexString(SHA256.HashData(data)),Length=data.Length};
        try{await files.Install(outside,progress,token);throw new Exception("Accepted unsafe archive");}catch(InvalidDataException){}
        Check(!File.Exists(Path.Combine(files.Root,"outside.exe"))&&files.Version(item)=="2","Unsafe archive rejected");
        Check(!ComponentFiles.Allowed(new("https://example.org/file"))&&!ComponentFiles.Allowed(new("http://github.com/")),"Only approved HTTPS sources");
        File.WriteAllText(Path.Combine(root,"keep.txt"),"operator");
        files.Remove(item);
        Check(files.Version(item)==null&&File.ReadAllText(Path.Combine(root,"keep.txt"))=="operator","Only selected component removed");
        var other=Path.Combine(files.Root,item.Id);Directory.CreateDirectory(other);
        File.WriteAllText(Path.Combine(other,"other.txt"),"unmanaged");
        files.Remove(item);
        Check(File.Exists(Path.Combine(other,"other.txt")),"Unmanaged folder retained");
        Check(ComponentPackage.All.All(p=>ComponentFiles.Allowed(new Uri(p.Source))&&p.Hash.Length==64),"Pinned component catalog");
    }
    sealed class CancelAfterChunk(CancellationTokenSource cancel):IProgress<TransferStatus>
    {
        public void Report(TransferStatus report){if(report.Done>=2_000_000)cancel.Cancel();}
    }
    static async Task Network()
    {
        var files=new ComponentFiles(Path.Combine(root,"download"));
        var package=ComponentPackage.Base;
        using var pause=new CancellationTokenSource();
        using var limit=new CancellationTokenSource(TimeSpan.FromMinutes(14));
        try{await files.Install(package,new CancelAfterChunk(pause),pause.Token);}
        catch(OperationCanceledException)when(pause.IsCancellationRequested){}
        Check(files.Pending(package)>0&&files.Pending(package)<package.Length,"Paused real model transfer");
        await files.Install(package,new Progress<TransferStatus>(),limit.Token);
        Check(files.Version(package)==package.Version&&files.Size(package)>=package.Length,"Real model download, resume and digest");
        files.Remove(package);
    }
    static async Task Speech(string archive,string sample)
    {
        var files=new ComponentFiles(Path.Combine(root,"recognition"));
        Directory.CreateDirectory(files.Root);
        var speech=ComponentPackage.Speech;
        File.Copy(archive,files.Part(speech));
        Check(files.Pending(speech)==speech.Length,"Exact release ZIP size");
        await Task.Run(()=>files.Install(speech,new Progress<TransferStatus>(),CancellationToken.None));
        Check(files.Version(speech)==speech.Version,"Release ZIP digest, extraction and version");
        var command=new ProcessStartInfo(files.Entry(speech)){UseShellExecute=false,CreateNoWindow=true,ArgumentList={"--verify",Path.GetFullPath(sample)}};
        using var run=Process.Start(command)!;
        await run.WaitForExitAsync().WaitAsync(TimeSpan.FromSeconds(90));
        Check(run.ExitCode==0,"Extracted recognizer transcribes test file without microphone");
        files.Remove(speech);
    }
    static async Task Ui(bool live)
    {
        int writes=0;
        using var http=new HttpClient(new Handler(req=>{
            if(req.Method!=HttpMethod.Get)writes++;
            object payload=req.RequestUri!.AbsolutePath=="/api/version"?new{version="0.40.24"}:new{models=new[]{new{name=LocalModel.Small,size=3324175492L}}};
            return new(HttpStatusCode.OK){Content=JsonContent.Create(payload)};
        })){BaseAddress=new("http://127.0.0.1/")};
        var engine=new LocalEngine(live?null:http);
        const BindingFlags flags=BindingFlags.NonPublic|BindingFlags.Instance;
        foreach(string language in new[]{"ru","uk"})
        {
            var store=new StateStore(Path.Combine(root,language));
            var state=store.Load();state.Language=language;state.ComputerName=language=="ru"?"Трансляция":"Трансляція";state.ComparisonPrimary=false;state.TelegramAutoConnect=false;
            state.WindowState="Normal";state.SettingsCategory="components";state.SongQueue.Add("preserved.pptx");store.Save(state);
            var window=new MainWindow(store){Left=-20000,Top=-20000,Width=1920,Height=1080,ShowActivated=false,ShowInTaskbar=false,
                OutputDisplays=()=>[],ComponentEngine=engine};
            object? Field(string key)=>typeof(MainWindow).GetField(key,flags)!.GetValue(window);
            window.Show();typeof(MainWindow).GetMethod("Settings",flags)!.Invoke(window,null);window.UpdateLayout();
            Button Button(string tag)=>Find<Button>(window).Single(b=>Equals(b.Tag,tag));
            void Click(string tag)=>Button(tag).RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
            Click("SettingsCategory:components");
            await Task.Delay(550);
            await ((Task)Field("componentWork")!).WaitAsync(TimeSpan.FromSeconds(8));
            window.UpdateLayout();
            var inventory=(ModelInventory)Field("inventory")!;
            Check(inventory.Models.ContainsKey(LocalModel.Small)&&inventory.Online,"Detect existing Qwen without download · "+language);
            Check(!Find<Button>(window).Any(b=>Equals(b.Tag,"Install:ollama"))&&Button("Remove:"+LocalModel.Small)!=null,"Existing engine and model shown");
            Check(Button("Install:speech")!=null&&Button("Install:whisper-small")!=null&&Button("Install:whisper-base")!=null,"Optional speech choices");
            Check(!Directory.Exists(Path.Combine(store.DirectoryPath,"ServiceCenter.Components"))&&writes==0,"Opening settings performs no install or removal");
            var view=(StackPanel)Field("settingsRoot")!;
            if(Environment.GetEnvironmentVariable("SERVICECENTER_TEST_VIEWS") is {} folder)
            {
                Directory.CreateDirectory(folder);
                var bitmap=new RenderTargetBitmap((int)Math.Ceiling(view.ActualWidth),(int)Math.Ceiling(view.ActualHeight),96,96,PixelFormats.Pbgra32);
                var art=new DrawingVisual();
                using(var dc=art.RenderOpen()){
                    dc.DrawRectangle(new SolidColorBrush(Color.FromRgb(18,26,36)),null,new Rect(view.RenderSize));
                    dc.DrawRectangle(new VisualBrush(view),null,new Rect(view.RenderSize));
                }
                bitmap.Render(art);var png=new PngBitmapEncoder();png.Frames.Add(BitmapFrame.Create(bitmap));
                using var file=File.Create(Path.Combine(folder,"components-"+language+".png"));png.Save(file);
            }
            Click("SettingsCategory:assistant");window.UpdateLayout();
            Click("SettingsCategory:components");await Task.Delay(250);
            var closed=new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            window.Closed+=(_,_)=>closed.TrySetResult();
            window.Close();await closed.Task.WaitAsync(TimeSpan.FromSeconds(15));
            var saved=store.Load();
            Check(!window.IsVisible&&saved.CleanExit&&saved.SongQueue.Contains("preserved.pptx"),"Close and preserve profile");
        }
    }
    [STAThread]static int Main(string[] args)
    {
        var app=new Application{ShutdownMode=ShutdownMode.OnExplicitShutdown};
        MainWindow.EnsureDesignResources(app);
        Exception? error=null;
        app.Startup+=async(_,_)=>{
            try
            {
                await Files();
                if(args.Contains("--network"))await Network();
                if(args is ["--live",var archive,var sample])await Speech(archive,sample);
                await Ui(args.Contains("--live"));
            }
            catch(Exception ex){error=ex;}
            finally{app.Shutdown();}
        };
        app.Run();
        if(error!=null){Console.Error.WriteLine(error);return 1;}
        Console.WriteLine("UPDATE 0.31.3 CHECKS PASSED");return 0;
    }
}
