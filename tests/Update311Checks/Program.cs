// SPDX-License-Identifier: GPL-3.0-only
using System.IO;
using System.IO.Compression;
using System.Xml.Linq;
using System.Net;
using System.Net.Http;
using System.Net.Http.Json;
using System.Reflection;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using ServiceCenter;
using ServiceCenter.Assistant;
using ServiceCenter.Comparison;
using ServiceCenter.Computers;
using ServiceCenter.Speech;

static class Program
{
    static readonly string root=Path.Combine(Path.GetTempPath(),"ComputerCheck-"+Guid.NewGuid().ToString("N"));
    static void Check(bool ok,string label)
    {
        if(!ok)throw new Exception(label);
        Console.WriteLine("PASS "+label);
    }
    const BindingFlags flags=BindingFlags.Instance|BindingFlags.NonPublic;
    static object? Field(MainWindow w,string key)=>typeof(MainWindow).GetField(key,flags)!.GetValue(w);
    static bool Ready(MainWindow w)=>(bool)typeof(MainWindow).GetProperty("TransferReady",flags)!.GetValue(w)!;
    static IEnumerable<T> Find<T>(DependencyObject parent) where T:DependencyObject
    {
        if(parent is T value)yield return value;
        for(int i=0;i<VisualTreeHelper.GetChildrenCount(parent);i++)
            foreach(var item in Find<T>(VisualTreeHelper.GetChild(parent,i)))yield return item;
    }
    static T Get<T>(Window window,string key) where T:FrameworkElement
    {
        window.UpdateLayout();
        return Find<T>(window).FirstOrDefault(x=>Equals(x.Tag,key))??throw new Exception("Missing "+key);
    }
    static void Click(Window w,string key)=>Get<Button>(w,key).RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
    static async Task Until(Func<bool> ready,string label)
    {
        var by=DateTime.UtcNow.AddSeconds(24);
        while(!ready()&&DateTime.UtcNow<by)await Task.Delay(75);
        Check(ready(),label);
    }
    static void Capture(MainWindow w,string name)
    {
        if(Environment.GetEnvironmentVariable("SERVICECENTER_TEST_VIEWS") is not {} folder)return;
        Directory.CreateDirectory(folder);
        w.UpdateLayout();
        var view=(StackPanel)Field(w,"settingsRoot")!;
        var bitmap=new RenderTargetBitmap((int)Math.Ceiling(view.ActualWidth),(int)Math.Ceiling(view.ActualHeight),96,96,PixelFormats.Pbgra32);
        var visual=new DrawingVisual();
        using(var dc=visual.RenderOpen()){
            dc.DrawRectangle(new SolidColorBrush(Color.FromRgb(18,26,36)),null,new Rect(view.RenderSize));
            dc.DrawRectangle(new VisualBrush(view),null,new Rect(view.RenderSize));
        }
        bitmap.Render(visual);var png=new PngBitmapEncoder();png.Frames.Add(BitmapFrame.Create(bitmap));
        using var file=File.Create(Path.Combine(folder,name+".png"));png.Save(file);
    }
    sealed class Model:HttpMessageHandler
    {
        internal volatile bool Available=true;
        internal volatile bool Loaded;
        internal int Commands;
        internal bool Pulled;
        internal int Attempts;
        internal bool Cancelled;
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request,CancellationToken token)
        {
            if(!Available)throw new HttpRequestException();
            object value;
            switch(request.RequestUri!.AbsolutePath)
            {
                case "/api/tags":value=new{models=Pulled?new[]{new{name=LocalModel.Default,size=50},new{name=LocalModel.Large,size=60}}:new[]{new{name=LocalModel.Default,size=50}}};break;
                case "/api/pull":
                    var body=await request.Content!.ReadFromJsonAsync<System.Text.Json.JsonElement>(token);
                    if(body.GetProperty("model").GetString()!=LocalModel.Large)throw new Exception("Wrong model");
                    if(++Attempts==1)
                    {
                        try{await Task.Delay(20000,token);}catch(OperationCanceledException){Cancelled=true;throw;}
                    }
                    Pulled=true;value=new{status="success"};break;
                case "/api/version":value=new{version="test"};break;
                case "/api/ps":value=new{models=Loaded?new[]{new{name=LocalModel.Default,size=50}}:[]};break;
                case "/api/generate":
                    var requestBody=await request.Content!.ReadFromJsonAsync<System.Text.Json.JsonElement>(token);
                    Loaded=requestBody.GetProperty("keep_alive").GetInt32()!=0;Commands++;
                    value=new{done=true};break;
                default:value=new{message=new{content="Ответ из второй копии"}};break;
            }
            return new HttpResponseMessage(HttpStatusCode.OK){Content=JsonContent.Create(value)};
        }
    }
    static string SlideFile(string name,string words)
    {
        string path=Path.Combine(root,name+".pptx");
        DeckFactory.Empty(path);
        using var zip=ZipFile.Open(path,ZipArchiveMode.Update);
        using var stream=zip.GetEntry("ppt/slides/slide1.xml")!.Open();
        var doc=XDocument.Load(stream);
        XNamespace p="http://schemas.openxmlformats.org/presentationml/2006/main";
        XNamespace a="http://schemas.openxmlformats.org/drawingml/2006/main";
        var shape=new XElement(p+"sp",
            new XElement(p+"nvSpPr",new XElement(p+"cNvPr",new XAttribute("id",5),new XAttribute("name","Test")),new XElement(p+"cNvSpPr"),new XElement(p+"nvPr")),
            new XElement(p+"spPr"),
            new XElement(p+"txBody",new XElement(a+"bodyPr"),new XElement(a+"lstStyle"),
                new XElement(a+"p",new XElement(a+"r",new XElement(a+"t",words)))));
        doc.Descendants(p+"spTree").First().Add(shape);
        stream.SetLength(0);stream.Position=0;doc.Save(stream);
        return path;
    }
    static async Task Run()
    {
        var engine=new Model();
        using var http=new HttpClient(engine){BaseAddress=new("http://127.0.0.1/")};
        StateStore Profile(string name,bool primary)
        {
            var store=new StateStore(Path.Combine(root,name));
            var s=store.Load();s.ComputerName=name;s.Standalone=false;s.ComparisonPrimary=primary;
            s.TelegramAutoConnect=false;s.WindowState="Normal";s.SettingsCategory="computers";
            s.AssistantPort=0;s.ComparisonPort=0;s.SongQueue.Add(name+".pptx");
            store.Save(s);return store;
        }
        var a=Profile("Проектор",true);var b=Profile("Титры",false);
        SpeechConnection? fake=null;int starts=0;
        async Task TestInput(bool start,CancellationToken token)
        {
            if(start)
            {
                starts++;fake=new SpeechConnection();
                await fake.Connect(await LocalSpeechLink.Read(token),token);
                await fake.Send("text","Проверка канала",token);
            }
            else if(fake!=null){await fake.DisposeAsync();fake=null;}
        }
        MainWindow Open(StateStore store)
        {
            var w=new MainWindow(store){Left=-25000,Top=-25000,Width=1500,Height=900,ShowInTaskbar=false,ShowActivated=false,
                CaptionDevices=()=>[new("test-source","Пульт · USB Audio",2)],TestSpeechControl=TestInput,
                ComponentEngine=new(http),ComputerLoopbackOnly=true,OutputDisplays=()=>[],TrialModel=name=>new LocalModel(name,http)};
            w.Show();typeof(MainWindow).GetMethod("Settings",flags)!.Invoke(w,null);
            Click(w,"SettingsCategory:computers");return w;
        }
        string FileFor(StateStore store)=>Path.Combine(store.DirectoryPath,"computers.dpapi");
        var trial=new PairPrompt("Peer","000007",false);
        Check(!trial.Submit("bad")&&trial.Attempts==3&&trial.Submit("000007"),"Leading zeros and invalid input");
        var wrong=new PairPrompt("Peer","123456",false);
        for(int i=0;i<3;i++)wrong.Submit("000000");
        Check(!await wrong.Decision&&!wrong.Submit("123456"),"Three mistakes cancel this request");
        var legacy=Open(Profile("Legacy",true));var oldPeer=Open(Profile("OldPeer",false));
        Get<ComboBox>(legacy,"ComputerAddress").SelectedItem="127.0.0.1";
        Click(legacy,"InviteComputer");
        await Until(()=>Field(legacy,"computerPair")!=null,"Prepare legacy invitation");
        Click(legacy,"ManualComputer");Click(oldPeer,"ManualComputer");
        Get<TextBox>(oldPeer,"ComputerCode").Text=Get<TextBox>(legacy,"Invitation").Text;
        Click(oldPeer,"JoinComputer");
        await Until(()=>Ready(legacy)&&Ready(oldPeer),"Manual long code remains compatible");
        oldPeer.Close();legacy.Close();
        await Until(()=>!oldPeer.IsVisible&&!legacy.IsVisible,"Close manual connection");
        var main=Open(a);var other=Open(b);
        Capture(main,"computer-start");
        Get<ComboBox>(main,"ComputerAddress").SelectedItem="127.0.0.1";
        Click(main,"InviteComputer");
        await Until(()=>Field(main,"computerPair")!=null,"Generate invitation in settings");
        Click(main,"ManualComputer");
        var code=Get<TextBox>(main,"Invitation").Text;
        var old=ComputerPair.Join(code);
        Check(!File.Exists(FileFor(a)),"No persistent invitation");
        Click(other,"DiscoverComputer");
        await Until(()=>Field(other,"shortCode") is string {Length:6}&&Field(main,"computerPrompt")!=null,"Discover primary and display code only on secondary");
        string digits=Get<TextBlock>(other,"ShowComputerPin").Text;
        Capture(main,"computer-entry");
        var pin=Get<TextBox>(main,"EnterComputerPin");
        pin.Text=digits=="000000"?"111111":"000000";Click(main,"VerifyComputerPin");
        Check(!File.Exists(FileFor(a))&&!File.Exists(FileFor(b))&&((PairPrompt)Field(main,"computerPrompt")!).Attempts==2,"Wrong digits do not save a pair");
        pin.Text=digits;Click(main,"VerifyComputerPin");
        await Until(()=>Field(other,"computerPrompt")!=null,"Matching digits request confirmation");
        Check(!File.Exists(FileFor(a))&&!File.Exists(FileFor(b)),"No persistent credentials before confirmation");
        Click(other,"ConfirmComputer");
        await Until(()=>Ready(main)&&Ready(other),"Single invitation establishes material channel");
        Check(!new MachineLoad(101,1,2,null,null,null,null).Valid&&!new MachineLoad(0,3,2,null,null,null,null).Valid,"Reject invalid telemetry");
        await Until(()=>Get<TextBlock>(main,"Load0_2").Text.Contains("%")&&Get<TextBlock>(other,"Load1_2").Text.Contains("/"),"CPU and RAM in both directions");
        Console.WriteLine("GPU "+Get<TextBlock>(main,"Load2_2").Text+" temperature "+Get<TextBlock>(main,"Load4_2").Text);
        Check(Get<Button>(main,"LinkBadge").Content.ToString()!.Contains("на связи"),"Online footer");
        var first=ComputerPair.Read(FileFor(a));var second=ComputerPair.Read(FileFor(b));
        Check(first.Peer=="Титры"&&second.Peer=="Проектор"&&first.Address.Key==second.Address.Key&&first.Address.Key!=old.Address.Key&&first.Invitation=="","Rotate key and save both identities");
        Check(!File.ReadAllText(FileFor(a)).Contains(first.Address.Key)&&!File.ReadAllText(b.FilePath).Contains("SCPC1-"),"Protected storage separate from profile");
        Check(Field(main,"assistantPair")==null&&Field(other,"speechReceiver")==null,"No implicit microphone or model access");
        await ComparisonLink.Fetch((string)Field(other,"comparisonRemoteCode")!,CancellationToken.None,probe:true);
        Check(true,"Comparison probe via negotiated ticket");
        var diagnostics=await (Task<DiagnosticSnapshot>)typeof(MainWindow).GetMethod("Diagnose",flags)!.Invoke(main,[CancellationToken.None])!;
        string report=diagnostics.Export();
        Check(diagnostics.Lines.Any(x=>x.Name=="Связь между ПК"&&x.Level==ServiceLevel.Ready)&&
            diagnostics.Lines.Any(x=>x.Name=="Нагрузка · второй ПК"&&x.Summary.Contains("RAM"))&&
            !report.Contains("127.0.0.1")&&!report.Contains(first.Address.Key)&&!report.Contains("Титры"),
            "Paired diagnostics include remote telemetry without identity or pairing secrets");
        var primaryState=(AppState)Field(main,"state")!;var secondaryState=(AppState)Field(other,"state")!;
        Task<string> Route(PhoneTarget target,PhoneAction action,string argument="")=>(Task<string>)typeof(MainWindow).GetMethod("RoutePhone",flags)!
            .Invoke(main,[target,action,argument,CancellationToken.None])!;
        primaryState.ServiceActive=true;
        Check((await Route(PhoneTarget.Secondary,PhoneAction.Lock)).Contains("не запущено")&&!secondaryState.PhoneLocked,"Inactive secondary refuses control");
        secondaryState.ServiceActive=true;
        await Route(PhoneTarget.Secondary,PhoneAction.Lock);
        Check(secondaryState.PhoneLocked&&!primaryState.PhoneLocked,"Independent secondary guard");
        Check((await Route(PhoneTarget.Both,PhoneAction.Status)).Contains("заблокировано"),"Status remains accessible");
        Check((await Route(PhoneTarget.Secondary,PhoneAction.Show)).Contains("заблокировано"),"Guard blocks projection");
        string queue=await Route(PhoneTarget.Both,PhoneAction.Queue);
        Check(queue.Contains("Проектор")&&queue.Contains("Титры")&&!queue.Contains(".pptx"),"Independent queue titles while locked");
        Check((await Route(PhoneTarget.Secondary,PhoneAction.Music)).Contains("заблокировано"),"Media lock enforced");
        await Route(PhoneTarget.Both,PhoneAction.Unlock);
        Check((await Route(PhoneTarget.Secondary,PhoneAction.Shot)).Contains("нет слайда"),"No desktop fallback");
        string hallFile=SlideFile("1. Сверка","Первая строка песни");
        string streamFile=SlideFile("2. Сверка","Первая строка песни");
        string wrongFile=SlideFile("3. Сверка","Другая песня");
        var oldHall=primaryState.SongQueue.ToArray();var oldStream=secondaryState.SongQueue.ToArray();
        primaryState.SongQueue.Clear();primaryState.SongQueue.Add(hallFile);
        secondaryState.SongQueue.Add(wrongFile);
        var mismatch=await Route(PhoneTarget.Both,PhoneAction.Open,"1");
        Check(mismatch.Contains("различаются")&&primaryState.OpenSong!=hallFile&&secondaryState.OpenSong!=wrongFile,"Mismatched versions refused before opening");
        secondaryState.SongQueue[1]=streamFile;
        var shown=QueuePage.Read(await Route(PhoneTarget.Secondary,PhoneAction.SelectionList,"?Сверка"));
        Check(shown is {Count:1}&&shown.Text.Contains("Сверка")&&!shown.Text.Contains(root),"Remote filtered queue contains titles only");
        secondaryState.SongQueue.Reverse();
        string staleReply=await Route(PhoneTarget.Secondary,PhoneAction.SelectionOpen,shown!.Select(1));
        Check(staleReply.Contains("устарел")&&secondaryState.OpenSong!=streamFile,"Remote reorder cancels selection");
        secondaryState.SongQueue.Reverse();
        Check((await Route(PhoneTarget.Secondary,PhoneAction.SelectionOpen,shown.Select(1))).Contains("устарел"),"Consumed selection cannot replay");
        string pairResult=await Route(PhoneTarget.Both,PhoneAction.Open,"1");
        Check(primaryState.OpenSong==hallFile&&secondaryState.OpenSong==streamFile,"Two queues in different order · "+pairResult);
        secondaryState.SongQueue.Add(wrongFile);
        Task Say(string message)=>(Task)typeof(MainWindow).GetMethod("RunJarvis",flags)!.Invoke(main,[message,CancellationToken.None])!;
        await Say("Найди песню «Сверка» на трансляции");
        await Say("Открой вторую");
        Check(secondaryState.OpenSong==wrongFile&&primaryState.OpenSong==hallFile,"Desktop follow-up uses stream result position, hall unchanged");
        primaryState.SongQueue.Clear();primaryState.SongQueue.AddRange(oldHall);
        secondaryState.SongQueue.Clear();secondaryState.SongQueue.AddRange(oldStream);
        foreach(var host in new[]{main,other})
            typeof(MainWindow).GetMethod("ClosePresentation",flags)!.Invoke(host,null);
        // Opening the verified pair switched the main workspace to presenter mode.
        typeof(MainWindow).GetMethod("Settings",flags)!.Invoke(main,null);
        Click(main,"SettingsCategory:computers");
        var sample=new PngBitmapEncoder();
        sample.Frames.Add(BitmapFrame.Create(BitmapSource.Create(8,8,96,96,PixelFormats.Bgr32,null,new byte[256],32)));
        using var stream=new MemoryStream();sample.Save(stream);
        string encoded=MainWindow.PhoneJpeg(stream.ToArray());
        Check(encoded.StartsWith("jpeg:")&&Convert.FromBase64String(encoded[5..]) is [255,216,..],"Output-only JPEG encoding");
        Check(!secondaryState.PhoneLocked&&!primaryState.PhoneLocked,"Unlock through paired channel");
        var ticket=(Guid)Field(other,"phoneTicket")!;
        void Deliver(long stamp)=>typeof(MainWindow).GetMethod("ReceivePhone",flags)!.Invoke(other,
            [new ComputerFrame(PhoneCommand:new(ticket,stamp,PhoneAction.Lock))]);
        Deliver(Environment.TickCount64-6000);Deliver(Environment.TickCount64);
        Check(!secondaryState.PhoneLocked,"Expired frame and reused ticket rejected");
        primaryState.ServiceActive=secondaryState.ServiceActive=false;
        other.Close();
        await Until(()=>!Ready(main)&&!(bool)Field(main,"computerOnline")!&&!other.IsVisible,"Offline status and teardown");
        Check(Get<TextBlock>(main,"SongLink").Text.Contains("Нет связи")&&!Get<Button>(main,"CompareLinked").IsEnabled,"Disconnected view and controls");
        using var timeout=new CancellationTokenSource(TimeSpan.FromSeconds(10));
        await Until(()=>Get<TextBlock>(main,"Load1_2").Text=="—"&&Get<Button>(main,"LinkBadge").Content.ToString()!.Contains("нет связи"),"Clear offline metrics and footer");
        bool replay=false;
        try{await new ComputerLink(old,"Replay",_=>replay=true).Run((_,_)=>Task.CompletedTask,()=>new(),(_,_)=>Task.CompletedTask,()=>Task.CompletedTask,_=>{},timeout.Token);}
        catch(Exception)when(!replay&&!timeout.IsCancellationRequested){}
        Check(!replay,"Consumed invitation rejected");
        async Task Enable(MainWindow window,StateStore profile,bool primary)
        {
            var panel=Get<Button>(window,"ReconnectComputer").Parent;
            var address=Get<TextBox>(window,"LinkedComputerAddress");
            Check(address.IsVisible&&!address.IsReadOnly&&address.Text=="127.0.0.1","Visible, editable primary IP");
            address.Text="203.0.113.1";
            Click(window,"ReconnectComputer");
            Check(ComputerPair.Read(FileFor(profile)).Address.Host=="127.0.0.1"&&address.Text=="203.0.113.1","Reject non-LAN address without saving or discarding input");
            address.Text="127.0.0.1";
            var options=Find<CheckBox>(panel).Where(x=>!Equals(x.Tag,"AllowRemoteMic")).ToList();
            Check(options.Count==(primary?2:3),"Role-specific service controls");
            foreach(var option in options)
            {
                option.IsChecked=true;
                option.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
            }
            if(!primary)
            {
                Get<ComboBox>(window,"CaptionDevice").SelectedIndex=1;
                Get<ComboBox>(window,"CaptionChannel").SelectedIndex=1;
            }
            Click(window,"ReconnectComputer");
            await Until(()=>!(bool)Field(window,"computerBusy")!&&ComputerPair.Read(FileFor(profile)) is {Model:true,Journal:true} saved&&saved.Captions!=primary,
                "Service choices saved through settings");
        }
        await Enable(main,a,true);
        (second with{Address=second.Address with{Host="127.0.0.2"}}).Save(FileFor(b));
        other=Open(b);
        await Until(()=>Ready(main)&&Ready(other),"Restored connection with optional services disabled on second PC");
        Check(ComputerPair.Read(FileFor(b)).Address==second.Address,"Automatically rediscover trusted host after stale IP");
        await Enable(other,b,false);
        await Until(()=>Ready(main)&&Ready(other)&&Field(main,"sharedPair")!=null,"Apply settings reconnects automatically");
        await Until(()=>Get<TextBlock>(other,"JournalLink").Text.Contains("Общие"),"Shared status reaches both windows");
        Click(main,"CheckComputer");Click(other,"CheckComputer");
        await Until(()=>Get<TextBlock>(main,"CheckResult").Text.Contains("ответ")&&Get<TextBlock>(other,"CheckResult").Text.Contains("ответ"),"Bidirectional link check");
        engine.Available=false;Click(other,"CheckComputer");
        await Until(()=>Get<TextBlock>(main,"ModelLink").Text.Contains("Ollama")&&Get<TextBlock>(other,"ModelLink").Text.Contains("Ollama"),"Model outage shown on both computers");
        Check(Ready(main)&&Ready(other),"Transfer unaffected by model outage");
        engine.Available=true;Click(main,"CheckComputer");
        await Until(()=>Get<TextBlock>(main,"ModelLink").Text==LocalModel.Default&&Get<TextBlock>(other,"ModelLink").Text==LocalModel.Default,"Model status recovers");
        await Until(()=>!((bool)Field(main,"checkingComputer")!),"Manual refresh completed");
        Capture(main,"computer-services");
        Capture(other,"computer-services-peer");
        bool Enabled(Window w,string id)=>Get<Button>(w,"Service:"+id).IsEnabled;
        Check(!Enabled(main,"StartSpeech")&&!ComputerPair.Read(FileFor(b)).RemoteMic,"Existing caption permission does not grant microphone control");
        Click(main,"Service:StartSpeech");
        await Until(()=>Get<TextBlock>(main,"ServiceMessage").Text.Contains("разрешения"),"Second PC refuses unapproved request");
        Check(starts==0,"Refusal never touches input");
        Click(main,"Service:LoadModel");
        await Until(()=>Enabled(main,"UnloadModel")&&engine.Loaded,"Primary preloads selected local model");
        Click(other,"Service:UnloadModel");
        await Until(()=>!engine.Loaded&&Enabled(main,"LoadModel"),"Secondary unloads model started by primary");
        Click(other,"Service:LoadModel");
        await Until(()=>engine.Loaded&&Enabled(main,"UnloadModel"),"Secondary starts model");
        Click(main,"Service:UnloadModel");
        await Until(()=>!engine.Loaded&&Enabled(main,"LoadModel"),"Primary unloads model without stopping engine");
        Check(engine.Commands==4,"Commands execute once");
        Get<CheckBox>(other,"AllowRemoteMic").IsChecked=true;
        Click(other,"ReconnectComputer");
        await Until(()=>Enabled(main,"StartSpeech")&&Ready(other),"Explicit microphone permission saved");
        Click(main,"Service:StartSpeech");
        await Until(()=>Enabled(main,"StopSpeech")&&Field(main,"computerCaption") is SubtitleSnapshot{Text:"Проверка канала"},"Primary starts selected input, captions delivered");
        await Until(()=>Get<TextBlock>(main,"Load0_2").Text.Contains("%"),"Fresh telemetry after reconnect");
        Capture(main,"service-controls");Capture(other,"service-input");
        Click(other,"Service:StopSpeech");
        await Until(()=>Enabled(main,"StartSpeech")&&fake==null,"Local operator stops remotely started microphone");
        Click(other,"Service:StartSpeech");
        await Until(()=>Enabled(main,"StopSpeech"),"Secondary activates input");
        Click(main,"Service:StopSpeech");
        await Until(()=>Enabled(main,"StartSpeech")&&fake==null,"Primary stops locally started input");
        Check(starts==2,"No duplicated input command");
        Click(main,"SettingsCategory:components");
        await Until(()=>Field(other,"peerReport") is LinkReport{Observe:false},"Stop remote requests when leaving diagnostics");
        Click(main,"LinkBadge");
        await Until(()=>Get<TextBlock>(main,"Load1_2").Text.Contains("/"),"Footer opens diagnostics and resumes telemetry");
        Click(main,"SettingsCategory:components");Click(main,"ScanPeer");
        await Until(()=>Get<Button>(main,"PeerInstall:QwenLarge").IsVisible&&Get<Button>(main,"PeerInstall:QwenLarge").IsEnabled,"Peer inventory available");
        Check(!Get<Button>(main,"PeerInstall:QwenSmall").IsEnabled&&engine.Attempts==0,"Installed Qwen protected, inspection does not download");
        Capture(main,"peer-catalog");
        Click(main,"PeerInstall:QwenLarge");
        await Until(()=>Get<Button>(main,"CancelPeerInstall").IsVisible&&engine.Attempts==1,"Remote model download started once");
        Click(main,"CancelPeerInstall");
        await Until(()=>engine.Cancelled&&Get<Button>(main,"PeerInstall:QwenLarge").IsEnabled,"Remote download cancelled");
        Click(main,"PeerInstall:QwenLarge");
        await Until(()=>engine.Pulled&&Equals(Get<Button>(main,"PeerInstall:QwenLarge").Content,"Установлено"),"Remote model installed via simulated engine");
        Check(engine.Attempts==2&&b.Load().AssistantModel==LocalModel.Default,"No automatic change of active model");
        Click(main,"SettingsCategory:computers");
        foreach(var window in new[]{main,other})
        {
            Get<TextBox>(window,"LinkedComputerAddress").Text="127.0.0.2";
            Click(window,"ReconnectComputer");
            await Until(()=>!(bool)Field(window,"computerBusy")!&&Get<TextBox>(window,"LinkedComputerAddress").Text=="127.0.0.2","New address displayed after apply");
        }
        await Until(()=>Ready(main)&&Ready(other)&&Field(main,"sharedPair")!=null,"Both roles reconnect on the new address");
        Check(ComputerPair.Read(FileFor(a)).Address.Key==first.Address.Key&&ComputerPair.Read(FileFor(b)).Address.Key==first.Address.Key,"No new pairing required");
        Click(main,"Service:StartSpeech");
        await Until(()=>Enabled(main,"StopSpeech"),"Start before link loss");
        main.Close();await Until(()=>!main.IsVisible&&fake==null&&!Ready(other),"Link loss stops remotely started microphone");
        other.Close();await Until(()=>!other.IsVisible,"Close paired secondary");
        bool live=Environment.GetEnvironmentVariable("SERVICECENTER_LINK_LIVE")=="1";
        other=Open(b);
        if(live)other.TrialModel=name=>new LocalModel(name);
        await Task.Delay(300);main=Open(a);
        await Until(()=>Ready(main)&&Ready(other)&&Field(main,"sharedPair")!=null,"Reverse start order, automatic reconnect, shared model and journal");
        Check(starts==3&&fake==null,"No microphone restart after reconnect");
        if(live)
        {
            Check((await new LocalModel(LocalModel.Default).Memory(default)).Size==null,"Live model not already in use");
            Click(main,"Service:LoadModel");
            await Until(()=>Enabled(main,"UnloadModel"),"Remote click loaded Qwen on real Ollama");
            var answer=await ModelRelay.Ask((string)Field(main,"assistantPair")!,[new("user","Напиши только слово Готово.")],CancellationToken.None);
            Check(!string.IsNullOrWhiteSpace(answer),"Local Ollama response over paired channel");
            Click(main,"Service:UnloadModel");
            await Until(()=>Enabled(main,"LoadModel"),"Remote click stopped real Qwen");
            await Task.Delay(1000);
            Check((await new LocalModel(LocalModel.Default).Memory(default)).Size==null,"Ollama confirms model released");
        }
        else Check((await ModelRelay.Ask((string)Field(main,"assistantPair")!,[new("user","тест")],CancellationToken.None)).Contains("второй копии"),"Model relay round trip with simulated Ollama");
        using var speechTimeout=new CancellationTokenSource(TimeSpan.FromSeconds(10));
        var local=await LocalSpeechLink.Read(speechTimeout.Token);
        await using(var mic=new SpeechConnection())
        {
            await mic.Connect(local,speechTimeout.Token);
            await mic.Send("text","Текст для оператора 3:16",speechTimeout.Token);
            await Until(()=>Field(main,"computerCaption") is SubtitleSnapshot{Text:"Текст для оператора 3:16"},"Local recognizer handshake and live caption");
            var host=(ComparisonHost)Field(main,"comparisonHost")!;
            host.SelectSongs([SlideFile("One","Свет в моём окне")]);
            var batch=await ComparisonLink.Fetch((string)Field(other,"comparisonRemoteCode")!,speechTimeout.Token);
            var copy=await SongComparison.Read(SlideFile("Two","Свет в твоём окне"),root);
            Check(batch.Length==1&&SongPair.Compare(batch.Single(),copy).Changes.Count>0,"Found changed PPTX lyrics during live captions");
            Check(Get<TextBlock>(main,"CaptionLink").Text.Contains("распознавание"),"UI shows active captions");
            Capture(main,"linked");
            await mic.Send("stopped","",speechTimeout.Token);
            await Until(()=>Field(main,"computerCaption") is SubtitleSnapshot{State:"paused",Text:""},"Caption clears on pause");
        }
        main.Close();other.Close();
        await Until(()=>!main.IsVisible&&!other.IsVisible,"Both windows close with services running");
        Check(a.Load().SongQueue.SequenceEqual(["Проектор.pptx"])&&b.Load().SongQueue.SequenceEqual(["Титры.pptx"]),"Independent queues preserved");
        bool rejected=false;
        try{new ComputerFrame(Model:"SCAI1-"+(first.Address with{Host="192.168.1.5"}).Encode()[6..]).Validate(IPAddress.Loopback,true);}
        catch(InvalidDataException){rejected=true;}
        Check(rejected,"Service tickets cannot redirect to another PC");
    }
    [STAThread]static int Main()
    {
        var app=new Application{ShutdownMode=ShutdownMode.OnExplicitShutdown};
        MainWindow.EnsureDesignResources(app);
        Exception? error=null;
        app.Startup+=async(_,_)=>{try{await Run();}catch(Exception ex){error=ex;}finally{app.Shutdown();}};
        app.Run();
        if(error!=null){Console.Error.WriteLine(error);return 1;}
        Console.WriteLine("COMPUTER LINK CHECKS PASSED");return 0;
    }
}
