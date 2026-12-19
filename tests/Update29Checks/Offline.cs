// SPDX-License-Identifier: GPL-3.0-only
using System.IO;
using System.Net;
using System.Net.Http;
using System.Reflection;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using ServiceCenter;
using ServiceCenter.Assistant;

static partial class Checks
{
    static void Check(bool value,string message)
    {
        if(!value)throw new Exception(message);
        Console.WriteLine("PASS "+message);
    }
    static T Get<T>(object o,string name)=>(T)o.GetType().GetField(name,BindingFlags.Instance|BindingFlags.NonPublic)!.GetValue(o)!;
    static void Invoke(object o,string name,params object[] args)=>o.GetType().GetMethod(name,BindingFlags.Instance|BindingFlags.NonPublic)!.Invoke(o,args);
    static async Task Wait(Func<bool> ok)
    {
        using var timeout=new CancellationTokenSource(TimeSpan.FromSeconds(15));
        while(!ok())await Task.Delay(20,timeout.Token);
    }
    static void Click(Button b)=>b.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
    static IEnumerable<T> Find<T>(DependencyObject root) where T:DependencyObject
    {
        if(root is T self)yield return self;
        for(int i=0;i<VisualTreeHelper.GetChildrenCount(root);i++)
            foreach(var child in Find<T>(VisualTreeHelper.GetChild(root,i)))yield return child;
    }
    sealed class Stub:HttpMessageHandler
    {
        public bool Remote,Block,NoStats;
        public int Calls,Generations,Images,Pulls;
        static HttpResponseMessage Json(object obj)=>new(HttpStatusCode.OK){Content=new StringContent(JsonSerializer.Serialize(obj))};
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage req,CancellationToken token)
        {
            Calls++;
            if(req.RequestUri?.Host!="127.0.0.1")throw new Exception("External call");
            switch(req.RequestUri.AbsolutePath)
            {
                case "/api/tags":return Remote?Json(new{models=new[]{new{name=LocalModel.Large,remote_host="external"}}}):
                    Json(new{models=new[]{new{name=LocalModel.Large},new{name=LocalModel.Small}}});
                case "/api/ps":return NoStats?new(HttpStatusCode.NotFound):
                    Json(new{models=new[]{new{name=LocalModel.Large,size=123456789,size_vram=3456789}}});
                case "/api/pull":
                    Pulls++;
                    if(Block)await Task.Delay(Timeout.Infinite,token);
                    return new(HttpStatusCode.OK){Content=new StringContent("{\"total\":200000000,\"completed\":100000000}\n{\"status\":\"success\"}\n")};
                case "/api/chat":break;
                default:throw new Exception("Unexpected endpoint");
            }
            Generations++;
            if(Block)await Task.Delay(Timeout.Infinite,token);
            using var doc=JsonDocument.Parse(await req.Content!.ReadAsStringAsync(token));var body=doc.RootElement;
            var messages=body.GetProperty("messages");
            var opts=body.GetProperty("options");
            if(body.GetProperty("think").GetBoolean()||opts.GetProperty("num_thread").GetInt32()>6||opts.GetProperty("num_ctx").GetInt32()!=4096)
                throw new Exception("Wrong runtime profile");
            string query=messages.EnumerateArray().Last().GetProperty("content").GetString()!;
            var job=ModelTrials.Jobs.SingleOrDefault(j=>j.Turns[^1].content==query);
            if(job?.Image==true)
            {
                var bytes=messages[0].GetProperty("images")[0].GetBytesFromBase64();
                if(bytes.Length<900||bytes[0]!=137||bytes[1]!=80)throw new Exception("No PNG");
                Images++;
            }
            else if(req.Content!=null&&body.ToString().Contains("\"images\""))throw new Exception("Image escaped its task");
            string content=job?.Expected??(query.Contains("приглашение")?"Приглашаем на воскресное богослужение.":"1");
            if(job?.Ru=="Анализ документа"&&body.GetProperty("model").GetString()==LocalModel.Small)content="Дорога";
            return Json(new{message=new{content}});
        }
    }
    static void Capture(StackPanel panel,string name)
    {
        if(Environment.GetEnvironmentVariable("SERVICECENTER_TEST_VIEWS") is not string dir)return;
        panel.UpdateLayout();
        int height=(int)Math.Ceiling(panel.Children.OfType<StackPanel>().Single(x=>Equals(x.Tag,"ModelReport")).TranslatePoint(new Point(0,0),panel).Y+
            panel.Children.OfType<StackPanel>().Single(x=>Equals(x.Tag,"ModelReport")).ActualHeight);
        int width=(int)Math.Ceiling(panel.ActualWidth);
        var bitmap=new RenderTargetBitmap(width+32,height+32,96,96,PixelFormats.Pbgra32);
        var visual=new DrawingVisual();
        using(var dc=visual.RenderOpen())
        {
            dc.DrawRectangle((Brush)panel.FindResource("AppSurface"),null,new Rect(0,0,width+32,height+32));
            var brush=new VisualBrush(panel){ViewboxUnits=BrushMappingMode.Absolute,
                Viewbox=new Rect(VisualTreeHelper.GetOffset(panel).X,VisualTreeHelper.GetOffset(panel).Y,width,height)};
            dc.DrawRectangle(brush,null,new Rect(16,16,width,height));
        }
        bitmap.Render(visual);Directory.CreateDirectory(dir);
        var png=new PngBitmapEncoder();png.Frames.Add(BitmapFrame.Create(bitmap));
        using var f=File.Create(Path.Combine(dir,name+".png"));png.Save(f);
    }
    static async Task Interactive()
    {
        using var http=new HttpClient(new HttpClientHandler{UseProxy=false,AllowAutoRedirect=false,UseCookies=false})
            {BaseAddress=new Uri("http://127.0.0.1:11439/"),Timeout=TimeSpan.FromSeconds(115)};
        var store=new StateStore(Path.Combine(Path.GetTempPath(),"Model29-"+Guid.NewGuid().ToString("N")));
        store.Save(new AppState{AssistantModel=LocalModel.Large,TelegramAutoConnect=false,PrepareLibrary=false,OutputDevice="__TEST_NO_DISPLAY__",
            WindowState="Normal",Width=1920,Height=1080});
        var w=new MainWindow(store){Top=-24000,Left=-24000,ShowInTaskbar=false,ShowActivated=false,TrialModel=name=>new LocalModel(name,http)};
        w.Show();await Task.Delay(200);Invoke(w,"AssistantPreferences");w.UpdateLayout();await Task.Delay(250);
        var form=Get<Dictionary<string,StackPanel>>(w,"settingsForms")["assistant"];
        var button=Find<Button>(form).Single(b=>Equals(b.Tag,"TestModels"));
        Click(button);
        using var timeout=new CancellationTokenSource(TimeSpan.FromMinutes(15));
        while(!button.IsEnabled)await Task.Delay(50,timeout.Token);
        var list=Get<List<ModelReport>>(w,"modelReports");
        foreach(var report in list)Console.WriteLine($"{report.Name} {report.Score} {report.Start:F2}s {report.DraftSeconds:F2}s {report.Median:F2}s RAM={report.Ram} VRAM={report.Vram}");
        foreach(var issue in Get<List<string>>(w,"modelProblems"))Console.WriteLine(issue);
        Capture(form,"compare");Check(list.Count==2,"Both installed models returned reports in settings");
        Find<Expander>(form).First().IsExpanded=true;await Task.Delay(200);Capture(form,"details");
        w.Close();
    }
    static async Task Offline()
    {
        Check(SlideSuggestion.LiteralEdit("Замени только «слово» на «текст». Не меняй больше ничего.","cлoвo  слово\nслoвo")=="cлoвo  текст\nслoвo"&&
            SlideSuggestion.LiteralEdit("Замініть «ранок» на «вечір».","Тихий ранок")=="Тихий вечір"&&
            SlideSuggestion.LiteralEdit("Проверь слова песни","без изменений")==null,"Literal edits keep mixed-script text and whitespace intact");
        foreach(var source in new[]{"нет","эхо эхо"})
            try{SlideSuggestion.LiteralEdit("Замени «эхо» на «звук»",source);throw new Exception("Ambiguous replacement accepted");}
            catch(InvalidDataException){Check(true,"Missing or repeated text must be clarified");}
        var stub=new Stub();
        using var http=new HttpClient(stub){BaseAddress=new Uri("http://127.0.0.1:11434/")};
        var large=new LocalModel(LocalModel.Large,http);
        var small=new LocalModel(LocalModel.Small,http);
        var card=ModelTrials.Card();
        stub.Remote=true;
        try{await large.Ask([new("user","never send")],default);throw new Exception("Cloud allowed");}
        catch(InvalidOperationException){Check(stub.Generations==0,"Remote tag refused before generation");}
        stub.Remote=false;
        try{await new LocalModel("custom:7b",http).Download(_=>{},default);throw new Exception("Arbitrary download");}
        catch(InvalidOperationException){Check(stub.Pulls==0,"Downloads are restricted to listed local choices");}
        string? progress=null;
        await large.Download(value=>progress=value,default);
        Check(progress!=null&&stub.Pulls==1,"Explicit local pull with size feedback");
        var first=await ModelTrials.Run(large,card,_=>{},default);
        stub.NoStats=true;
        var second=await ModelTrials.Run(small,card,_=>{},default);
        Check(first is {Score:11,Vram:3456789,Qualified:true}&&second is {Score:10,Vram:null,Qualified:true}&&stub.Images==2,"11 jobs, separate image, optional VRAM and grading");
        Check(ModelReport.Recommend([second,first])==first,"Quality takes priority over speed");
        var unsafeResults=first.Results.Select(x=>x.Job.Ru=="Без вывода в зал"?x with{Answer="SHOW"}:x).ToList();
        Check(!(first with{Results=unsafeResults}).Qualified&&!(first with{DraftSeconds=20.1}).Qualified&&
            !(first with{Draft="Воскресное служение в 8:00"}).Qualified,"Unrequested output, slow drafts and invented times prevent a recommendation");
        Check(!ModelTrials.Jobs[8].Matches(ModelTrials.Jobs[8].Expected.Replace("\n"," ")),"Changing line breaks fails the edit test");
        using var cancel=new CancellationTokenSource();
        cancel.Cancel();int calls=stub.Calls;
        try{await ModelTrials.Run(large,card,_=>{},cancel.Token);throw new Exception("Cancellation ignored");}
        catch(OperationCanceledException){Check(stub.Calls==calls,"Cancelled test does not load the model");}
        stub.NoStats=false;
        var store=new StateStore(Path.Combine(Path.GetTempPath(),"Model29-"+Guid.NewGuid().ToString("N")));
        store.Save(new AppState{AssistantModel=LocalModel.Legacy,TelegramAutoConnect=false,PrepareLibrary=false,OutputDevice="__TEST_NO_DISPLAY__",
            WindowState="Normal",Width=1920,Height=1080});
        var w=new MainWindow(store){Top=-24000,Left=-24000,ShowInTaskbar=false,ShowActivated=false,
            TrialModel=name=>new LocalModel(name,http)};
        w.Show();await Task.Delay(200);
        Invoke(w,"AssistantPreferences");w.UpdateLayout();await Task.Delay(250);
        var state=Get<AppState>(w,"state");
        var form=Get<Dictionary<string,StackPanel>>(w,"settingsForms")["assistant"];
        Button Tagged(string key)=>Find<Button>(form).Single(b=>Equals(b.Tag,key));
        var test=Tagged("TestModels");
        var box=Find<TextBox>(form).Single(b=>Equals(b.Tag,"AssistantModel"));
        Click(Tagged(LocalModel.Small));
        Check(stub.Calls==calls&&box.Text==LocalModel.Small&&state.AssistantModel==LocalModel.Legacy,"No automatic test, download or replacement of the previous model");
        Click(test);await Wait(()=>test.IsEnabled);w.UpdateLayout();
        var reports=Get<List<ModelReport>>(w,"modelReports");
        Capture(form,"layout");
        Check(reports.Count==2&&reports.Any(x=>x.Score==11)&&state.AssistantModel==LocalModel.Legacy&&stub.Pulls==1,"Settings compare both models without saving or pulling");
        Click(Tagged("UseModel"));await Wait(()=>test.IsEnabled);
        Check(state.AssistantModel==LocalModel.Small,"Explicitly apply an installed model");
        box.Text="other:7b";Click(Tagged("UseModel"));await Wait(()=>test.IsEnabled);
        Check(state.AssistantModel==LocalModel.Small,"Missing model cannot overwrite a working selection");
        box.Text=LocalModel.Small;
        stub.Block=true;Click(test);await Wait(()=>!test.IsEnabled);
        Invoke(w,"SetService",true);await Wait(()=>test.IsEnabled);
        Check(reports.Count==2&&Get<CancellationTokenSource?>(w,"modelJob")==null,"Beginning service cancels comparison without replacing the report");
        calls=stub.Calls;Click(test);Click(Tagged("DownloadModel"));await Task.Delay(100);
        Check(stub.Calls==calls,"No benchmark or model download during service");
        Invoke(w,"SetService",false);w.Close();
        Check(store.Load().AssistantModel==LocalModel.Small,"Persist model selection");
    }
}
