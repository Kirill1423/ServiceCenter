// SPDX-License-Identifier: GPL-3.0-only
using System.IO;
using System.Net;
using System.Net.Http;
using System.Net.Http.Json;
using System.Reflection;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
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
    sealed class Model:HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request,CancellationToken token)
        {
            object value=request.RequestUri!.AbsolutePath=="/api/tags"?new{models=new[]{new{name=LocalModel.Default}}}:
                new{message=new{content="Ответ из второй копии"}};
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK){Content=JsonContent.Create(value)});
        }
    }
    static async Task Run()
    {
        using var http=new HttpClient(new Model()){BaseAddress=new("http://127.0.0.1/")};
        StateStore Profile(string name,bool primary)
        {
            var store=new StateStore(Path.Combine(root,name));
            var s=store.Load();s.ComputerName=name;s.Standalone=false;s.ComparisonPrimary=primary;
            s.TelegramAutoConnect=false;s.WindowState="Normal";s.SettingsCategory="computers";
            s.AssistantPort=0;s.ComparisonPort=0;s.SongQueue.Add(name+".pptx");
            store.Save(s);return store;
        }
        var a=Profile("Проектор",true);var b=Profile("Титры",false);
        MainWindow Open(StateStore store)
        {
            var w=new MainWindow(store){Left=-25000,Top=-25000,Width=1500,Height=900,ShowInTaskbar=false,ShowActivated=false,
                OutputDisplays=()=>[],TrialModel=name=>new LocalModel(name,http)};
            w.Show();typeof(MainWindow).GetMethod("Settings",flags)!.Invoke(w,null);
            Click(w,"SettingsCategory:computers");return w;
        }
        string FileFor(StateStore store)=>Path.Combine(store.DirectoryPath,"computers.dpapi");
        var main=Open(a);var other=Open(b);
        Get<ComboBox>(main,"ComputerAddress").SelectedItem="127.0.0.1";
        Click(main,"InviteComputer");
        await Until(()=>Field(main,"computerPair")!=null,"Generate invitation in settings");
        var code=Get<TextBox>(main,"Invitation").Text;
        var old=ComputerPair.Join(code);
        Check(!File.Exists(FileFor(a)),"No persistent invitation");
        Get<TextBox>(other,"ComputerCode").Text=code;Click(other,"JoinComputer");
        await Until(()=>Ready(main)&&Ready(other),"Single invitation establishes material channel");
        var first=ComputerPair.Read(FileFor(a));var second=ComputerPair.Read(FileFor(b));
        Check(first.Peer=="Титры"&&second.Peer=="Проектор"&&first.Address.Key==second.Address.Key&&first.Address.Key!=old.Address.Key&&first.Invitation=="","Rotate key and save both identities");
        Check(!File.ReadAllText(FileFor(a)).Contains(first.Address.Key)&&!File.ReadAllText(b.FilePath).Contains("SCPC1-"),"Protected storage separate from profile");
        Check(Field(main,"assistantPair")==null&&Field(other,"speechReceiver")==null,"No implicit microphone or model access");
        await ComparisonLink.Fetch((string)Field(other,"comparisonRemoteCode")!,CancellationToken.None,probe:true);
        Check(true,"Comparison probe via negotiated ticket");
        other.Close();
        await Until(()=>!Ready(main)&&!(bool)Field(main,"computerOnline")!&&!other.IsVisible,"Offline status and teardown");
        using var timeout=new CancellationTokenSource(TimeSpan.FromSeconds(10));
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
            var options=Find<CheckBox>(panel).ToList();
            Check(options.Count==(primary?2:3),"Role-specific service controls");
            foreach(var option in options)
            {
                option.IsChecked=true;
                option.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
            }
            Click(window,"ReconnectComputer");
            await Until(()=>!(bool)Field(window,"computerBusy")!&&ComputerPair.Read(FileFor(profile)) is {Model:true,Journal:true} saved&&saved.Captions!=primary,
                "Service choices saved through settings");
        }
        await Enable(main,a,true);
        other=Open(b);
        await Until(()=>Ready(main)&&Ready(other),"Restored connection with optional services disabled on second PC");
        await Enable(other,b,false);
        await Until(()=>Ready(main)&&Ready(other)&&Field(main,"sharedPair")!=null,"Apply settings reconnects automatically");
        foreach(var window in new[]{main,other})
        {
            Get<TextBox>(window,"LinkedComputerAddress").Text="127.0.0.2";
            Click(window,"ReconnectComputer");
            await Until(()=>!(bool)Field(window,"computerBusy")!&&Get<TextBox>(window,"LinkedComputerAddress").Text=="127.0.0.2","New address displayed after apply");
        }
        await Until(()=>Ready(main)&&Ready(other)&&Field(main,"sharedPair")!=null,"Both roles reconnect on the new address");
        Check(ComputerPair.Read(FileFor(a)).Address.Key==first.Address.Key&&ComputerPair.Read(FileFor(b)).Address.Key==first.Address.Key,"No new pairing required");
        other.Close();await Until(()=>!other.IsVisible&&!Ready(main),"Disconnect shared services");
        main.Close();await Until(()=>!main.IsVisible,"Close paired host");
        other=Open(b);await Task.Delay(300);main=Open(a);
        await Until(()=>Ready(main)&&Ready(other)&&Field(main,"sharedPair")!=null,"Reverse start order, automatic reconnect, shared model and journal");
        Check((await ModelRelay.Ask((string)Field(main,"assistantPair")!,[new("user","тест")],CancellationToken.None)).Contains("второй копии"),"Model relay round trip with simulated Ollama");
        using var speechTimeout=new CancellationTokenSource(TimeSpan.FromSeconds(10));
        var local=await LocalSpeechLink.Read(speechTimeout.Token);
        await using(var mic=new SpeechConnection())
        {
            await mic.Connect(local,speechTimeout.Token);
            await mic.Send("text","Текст для оператора 3:16",speechTimeout.Token);
            await Until(()=>Field(main,"computerCaption") is SubtitleSnapshot{Text:"Текст для оператора 3:16"},"Local recognizer handshake and live caption");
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
        Console.WriteLine("UPDATE 0.31.2 CHECKS PASSED");return 0;
    }
}
