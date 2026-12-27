// SPDX-License-Identifier: GPL-3.0-only
using System.Diagnostics;
using System.IO;
using System.Reflection;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using ServiceCenter;

using ServiceCenter.Telegram;
using System.Windows.Threading;
using System.Security.Cryptography;

using ServiceCenter.Comparison;
using ServiceCenter.Telegram.Unigram;
using System.IO.Pipes;
using System.Text.Json;

static class ServiceChecks
{
    static T Get<T>(object o,string field)=>(T)o.GetType().GetField(field,BindingFlags.Instance|BindingFlags.NonPublic)!.GetValue(o)!;
    static object? Invoke(object o,string method,params object[] args)=>o.GetType().GetMethod(method,BindingFlags.Instance|BindingFlags.NonPublic)!.Invoke(o,args);
    static void Click(Button b)=>b.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
    static async Task Wait(Func<bool> ready)
    {
        var clock=Stopwatch.StartNew();
        while(!ready()&&clock.Elapsed.TotalSeconds<25)await Task.Delay(50);
        if(!ready())throw new Exception("Timeout waiting for presenter");
    }
    static IEnumerable<T> Find<T>(DependencyObject parent) where T:DependencyObject
    {
        if(parent is T typed)yield return typed;
        for(int i=0;i<VisualTreeHelper.GetChildrenCount(parent);i++)
            foreach(var element in Find<T>(VisualTreeHelper.GetChild(parent,i)))yield return element;
    }

    static RenderTargetBitmap Render(FrameworkElement view,string name)
    {
        view.UpdateLayout();
        int width=(int)Math.Ceiling(view.ActualWidth),height=(int)Math.Ceiling(view.ActualHeight);
        var image=new RenderTargetBitmap(width+24,height+24,96,96,PixelFormats.Pbgra32);
        var visual=new DrawingVisual();
        using(var dc=visual.RenderOpen())
        {
            dc.DrawRectangle((Brush)view.FindResource("AppBackground"),null,new Rect(0,0,width+24,height+24));
            var brush=new VisualBrush(view);
            brush.ViewboxUnits=BrushMappingMode.Absolute;brush.Viewbox=new Rect((Point)VisualTreeHelper.GetOffset(view),view.RenderSize);
            dc.DrawRectangle(brush,null,new Rect(new Point(12,12),view.RenderSize));
        }
        image.Render(visual);
        if(Environment.GetEnvironmentVariable("SERVICECENTER_TEST_VIEWS") is string dir)
        {
            Directory.CreateDirectory(dir);
            var png=new PngBitmapEncoder();png.Frames.Add(BitmapFrame.Create(image));
            using var f=File.Create(Path.Combine(dir,name+".png"));png.Save(f);
        }
        return image;
    }

    static readonly string root=Path.Combine(Path.GetTempPath(),"ServiceCenterService-"+Guid.NewGuid().ToString("N"));
    static void Check(bool ok,string name){if(!ok)throw new Exception(name);Console.WriteLine("PASS "+name);}
    [STAThread]static int Main()
    {
        var app=new Application{ShutdownMode=ShutdownMode.OnExplicitShutdown};
        Exception? failure=null;
        app.Startup+=async(_,_)=>{
            try{Directory.CreateDirectory(root);await Watchdog();await Run();}
            catch(Exception ex){failure=ex;}
            finally{PresentationLoader.CleanProfile();app.Shutdown();}
        };
        app.Run();
        if(failure!=null){Console.Error.WriteLine(failure);return 1;}
        Console.WriteLine("UPDATE 0.28.0 CHECKS PASSED");return 0;
    }

    static Button Tagged(Window window,string tag)
    {
        window.UpdateLayout();
        return Find<Button>(window).FirstOrDefault(b=>Equals(b.Tag,tag))??throw new Exception("No button "+tag);
    }
    static OutputWindow Surface(string name)
    {
        var surface=new OutputWindow(name,true){Left=-20000,Top=-20000,ShowInTaskbar=false,ShowActivated=false};
        surface.Show();return surface;
    }
    static async Task Watchdog()
    {
        string pipe="ServiceCenter.test."+Guid.NewGuid().ToString("N");
        var surface=Surface(pipe);
        var frame=Convert.ToBase64String(SlideBitmap.Encode(new Canvas{Width=320,Height=180,Background=Brushes.Blue},320));
        async Task Write(OutputMessage data)
        {
            using var client=new NamedPipeClientStream(".",pipe,PipeDirection.Out,PipeOptions.Asynchronous);
            await client.ConnectAsync(3000);
            using var writer=new StreamWriter(client){AutoFlush=true};
            await writer.WriteLineAsync(JsonSerializer.Serialize(data));
        }
        // Measure the actual transition, not the scheduling latency of a delayed test continuation.
        var image=Get<Image>(surface,"frame");
        var property=System.ComponentModel.DependencyPropertyDescriptor.FromProperty(Image.SourceProperty,typeof(Image));
        var cleared=new TaskCompletionSource<long>(TaskCreationOptions.RunContinuationsAsynchronously);
        long started=-1;
        void Transition(object? sender,EventArgs args)
        {
            if(image.Source!=null)started=Get<long>(surface,"heartbeat");
            else if(started>=0)cleared.TrySetResult(Environment.TickCount64-started);
        }
        property.AddValueChanged(image,Transition);
        await Write(new("live",1,"#00B050",Frame:frame));
        long held=await cleared.Task.WaitAsync(TimeSpan.FromSeconds(15));
        property.RemoveValueChanged(image,Transition);
        Console.WriteLine($"Output frame retained {held} ms after last heartbeat");
        Check(held>=5000,"Detached worker holds last frame for at least five seconds");
        Check(held<6200&&surface.IsVisible&&surface.LastFrame==null&&
            ((SolidColorBrush)surface.Background).Color==Color.FromRgb(0,176,80),"Five-second fallback to the selected chroma background");
        await Write(new("close",2));await Wait(()=>!surface.IsVisible);
    }
    static readonly DisplayInfo screen=new("PROJECTOR",1920,0,1920,1080,false);
    static MainWindow WindowFor(StateStore store)
    {
        var w=new MainWindow(store){Top=-20000,Left=-21000,ShowInTaskbar=false,ShowActivated=false,OutputDisplays=()=>[screen]};
        w.AudioProbe=()=>"Динамики (Realtek Audio)";
        w.ModelProbe=_=>Task.FromResult("Qwen");
        return w;
    }
    static async Task Run()
    {
        var store=new StateStore(Path.Combine(root,"profile"));
        var state=store.Load();
        state.Width=1600;state.Height=940;state.WindowState="Normal";state.PrepareLibrary=false;
        state.OutputDevice=screen.Device;state.OutputColor="#00B050";state.TelegramNotifications=true;
        var path=Path.Combine(root,"Воскресенье.pptx");
        using(var deck=new SongDeck(SongTemplate.Default(false)))deck.Save(path,new SongText([
            new SongPart("",["Первый слайд"],0),new SongPart("",["Второй слайд"],1),new SongPart("",["Третий слайд"],2)]),default);
        string track=Path.Combine(root,"missing.wav");
        var plan=ServicePlans.Create(state,"Воскресное служение");
        var first=ServicePlans.Append(plan,new(){Title="Вступление",Kind=MaterialKind.Announcement,Body="Добро пожаловать!"});
        var cue=ServicePlans.Append(plan,ServicePlans.FileItem(path));first.Done=true;plan.Current=cue.Id;
        state.ActivePlan=plan.Id;state.PlanMode=true;
        state.SongQueue.Add(Path.Combine(root,"Песня из очереди.pptx"));state.SongTracks[path]=track;
        store.Save(state);
        var w=WindowFor(store);w.Show();await Task.Delay(300);
        var a=Get<AppState>(w,"state");
        var output=Get<OutputController>(w,"output");
        var surface=Surface(output.PipeName);output.Start(screen,"#00B050",null);await Wait(()=>output.Connected);
        Check(Get<Window>(w,"serviceWindow")==null&&!Get<DispatcherTimer>(w,"serviceTimer").IsEnabled,"No automatic preflight");
        await Wait(()=>((PreparationBadge)Invoke(w,"Badge",path)!).State==PreparationState.Ready);
        Check(true,"Selected plan warms even with background library disabled");
        var originalFont=a.ActiveProjection.Font;
        a.ActiveProjection.Font="MissingFontMarker123";
        long beforeDiagnostics=output.FrameRevision;
        var report=await (Task<DiagnosticSnapshot>)Invoke(w,"Diagnose",CancellationToken.None)!;
        Check(report.Lines.Any(row=>row.Section=="output"&&row.Name=="Проектор"&&row.Level==ServiceLevel.Ready)&&
            report.Lines.Any(row=>row.Name=="Материалы"&&row.Level==ServiceLevel.Error)&&
            report.Lines.Any(row=>row.Name=="PowerPoint · PPTX"&&row.Level==ServiceLevel.Ready),"Diagnostics: active output, readable PPTX and missing track");
        Check(report.Lines.Any(row=>row.LocalOnly.Contains("MissingFontMarker123")),"Missing fonts visible locally");
        Check(report.Lines.Any(row=>row.LocalOnly.Contains("missing.wav")),"Missing track is identified locally");
        var reportFile=Path.Combine(root,"diagnostics.txt");report.SaveTo(reportFile);
        string exported=File.ReadAllText(reportFile);
        Check(exported.StartsWith("SINAI — Центр служения · ")&&exported==report.Export()&&exported.Contains("Материалы"),"Readable diagnostic file on disk");
        Check(exported.Contains(BuildInfo.Version)&&!new[]{root,screen.Device,"Воскресенье","missing.wav","Realtek","Qwen","MissingFontMarker123","Первый слайд"}.Any(exported.Contains),
            "Diagnostic report omits file, caption, model, font and device identifiers");
        a.ActiveProjection.Font=originalFont;
        Invoke(w,"Settings");Invoke(w,"SelectSettingsCategory","diagnostics");w.UpdateLayout();
        var scan=Tagged(w,"DiagnosticRun");var save=Tagged(w,"DiagnosticSave");
        Check(!save.IsEnabled,"Report disabled until complete");
        Click(scan);Click(scan);await Wait(()=>scan.Content?.ToString()=="Проверить систему");
        Check(!save.IsEnabled,"Cancelled diagnostics cannot export stale data");
        Click(scan);await Wait(()=>save.IsEnabled);
        Check(output.FrameRevision==beforeDiagnostics&&!a.ServiceActive,"Settings check leaves projector and service untouched");
        Invoke(w,"Presenter");
        Invoke(w,"RecordComparisons",new string[]{path},new int[]{2});
        Click(Tagged(w,"ServiceButton"));
        var panel=Get<Window>(w,"serviceWindow");await Wait(()=>Get<bool>(w,"probed"));
        ServiceRow Row(string id)=>Get<List<ServiceRow>>(w,"displayedRows").Single(r=>r.Id==id);
        Check(Row("screen").Level==ServiceLevel.Ready&&Row("peer").Level==ServiceLevel.Idle&&Row("sound").Level==ServiceLevel.Ready,
            "Diagnostics distinguish projector, isolated peer and audio output");
        Check(Row("compare").Level==ServiceLevel.Attention&&Row("compare").Details.Contains("Воскресенье")&&
            Row("slides").Level==ServiceLevel.Ready&&Row("tracks").Level==ServiceLevel.Error&&Row("tracks").Details.Contains(track),"Plan diagnostics, file-specific missing backing and actual comparison results");
        Render((FrameworkElement)panel.Content,"preflight");
        Click(Tagged(panel,"ServiceRow:tracks"));
        Check(Get<HashSet<string>>(w,"expandedChecks").Contains("tracks"),"Expandable diagnostic details");
        var cards=(System.Collections.IList)Get<object>(w,"chatCards");
        Invoke(w,"ReceiveChatNotice",new ChatNotice(0,-101,2,"Группа","До начала",null));
        Click(Tagged(panel,"BeginService"));await Task.Delay(120);
        Check(cards.Count==1,"Starting service keeps visible Telegram notifications");
        Check(a.ServiceActive&&store.Load().ServiceActive&&Get<bool>(Get<LibraryService>(w,"library"),"paused")&&
            Get<bool>(Get<PreparationWorker>(w,"preparation"),"paused"),"Mode saved, background workers paused");
        Invoke(w,"ReceiveChatNotice",new ChatNotice(0,-101,1,"Группа","Тест",null));
        Check(cards.Count==2&&a.TelegramNotifications,"New Telegram notifications appear during service");
        a.TelegramNotifications=false;
        Invoke(w,"ArrangeChatNotices");
        Invoke(w,"ReceiveChatNotice",new ChatNotice(0,-101,3,"Группа","Отключено",null));
        Check(cards.Count==0,"Service respects disabled Telegram notifications");
        a.TelegramNotifications=true;
        Invoke(w,"ScheduleTelegramRetry");
        Check(Get<long>(w,"telegramRetryAt")>Environment.TickCount64,"Disconnected Telegram schedules a delayed retry without immediate network access");
        Invoke(w,"ResetTelegramRetry");
        w.ModelProbe=_=>Task.FromException<string>(new IOException("offline"));w.AudioProbe=()=>null;
        Invoke(w,"CheckService",true);await Wait(()=>Get<CancellationTokenSource>(w,"serviceCheck")==null);
        Check(Get<NoticePresenter>(w,"noticeHost").Current?.Level==NoticeLevel.Warning,"Loss of device or model warns without preventing local control");
        Invoke(w,"OpenPresenter",path);await Wait(()=>a.OpenSong==path);
        Invoke(w,"StepPreview",1,false);await Task.Delay(800);
        var saved=store.Load();
        Check(saved.ServiceSlide==1&&saved.ServiceSlideCount>=2&&!saved.CleanExit&&saved.ServiceActive&&
            saved.Plans.Single().Current==cue.Id,"Service checkpoint saves the exact slide and independent plan state");
        var recovery=new StateStore(Path.Combine(root,"crash"));recovery.Save(saved);
        var fresh=new StateStore(Path.Combine(root,"fresh"));fresh.Save(saved);
        var png=SlideBitmap.Encode(new Canvas{Width=320,Height=180,Background=Brushes.Red},320);
        output.Send(png,2,3);await Wait(()=>surface.IsShowingFrame);
        w.OutputDisplays=()=>[screen with{Primary=true}];Invoke(w,"PollProjector");
        await Wait(()=>!surface.IsShowingFrame);
        Check(Get<bool>(w,"outputDeviceLost")&&!output.Live,"Primary monitor never receives the output");
        w.OutputDisplays=()=>[screen];Invoke(w,"PollProjector");await Task.Delay(200);
        Check(!Get<bool>(w,"outputDeviceLost")&&output.Connected&&!output.Live&&!surface.IsShowingFrame,"Same projector reconnects on background");
        Invoke(w,"SendToOutput");await Wait(()=>surface.IsShowingFrame);
        Check(output.LiveSlide==2,"Reprojection requires operator command");
        void AnswerClose(bool accept)
        {
            w.Dispatcher.BeginInvoke(DispatcherPriority.ApplicationIdle,new Action(()=>{
                var question=w.OwnedWindows.OfType<Window>().Single(d=>d.Title.Contains("закрыть программу"));
                Click(Find<Button>(question).Single(b=>Equals(b.Content,accept?"Подтвердить":"Отмена")));
            }));
            w.Close();
        }
        AnswerClose(false);
        Check(w.IsVisible&&surface.IsShowingFrame&&a.ServiceActive,"Declining accidental close preserves service and projection");
        AnswerClose(true);await Wait(()=>!w.IsVisible&&!surface.IsVisible);
        Check(store.Load().CleanExit&&!store.Load().ServiceActive,"Confirmed close releases projector and clears recovery marker");
        async Task<MainWindow> Restart(StateStore profile,bool resume)
        {
            var recovered=WindowFor(profile);
            var signal=new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
            var timer=new DispatcherTimer{Interval=TimeSpan.FromMilliseconds(120)};
            timer.Tick+=(_,_)=>{
                if(recovered.OwnedWindows.OfType<Window>().FirstOrDefault(d=>Equals(d.Tag,"ServiceRecovery")) is not {} dialog)return;
                timer.Stop();
                if(resume)Render((FrameworkElement)dialog.Content,"recovery");
                Click(Tagged(dialog,resume?"RestoreService":"FreshService"));signal.SetResult(true);
            };
            timer.Start();recovered.Show();await signal.Task.WaitAsync(TimeSpan.FromSeconds(10));
            await Task.Delay(140);return recovered;
        }
        var restore=await Restart(recovery,true);
        await Wait(()=>Get<AppState>(restore,"state").OpenSong==path&&Get<PresenterDocument>(restore,"presenterDocument")!=null);
        Check(Get<int>(restore,"previewSlide")==1&&Get<AppState>(restore,"state").ServiceActive&&
            !Get<OutputController>(restore,"output").Live&&!Get<MusicEngine>(restore,"music").IsPlaying&&Get<VideoSession>(restore,"video")==null,
            "Crash restoration resumes preview only with no audio, video or projection");
        Click(Tagged(restore,"ServiceButton"));
        var active=Get<Window>(restore,"serviceWindow");
        _=active.Dispatcher.BeginInvoke(DispatcherPriority.ApplicationIdle,new Action(()=>{
            var end=active.OwnedWindows.OfType<Window>().Single(d=>d.IsVisible);
            Click(Find<Button>(end).Single(b=>Equals(b.Content,"Подтвердить")));
        }));
        Click(Tagged(active,"EndService"));
        Check(!Get<bool>(Get<LibraryService>(restore,"library"),"paused")&&!Get<bool>(Get<PreparationWorker>(restore,"preparation"),"paused"),
            "Ending service re-enables background jobs");
        restore.Close();await Wait(()=>!restore.IsVisible);
        var restart=await Restart(fresh,false);
        var reset=Get<AppState>(restart,"state");
        Check(reset.OpenSong==null&&!reset.ServiceActive&&reset.Plans.Single().Current==null&&reset.Plans.Single().Steps.All(s=>!s.Done)&&
            reset.SongQueue.Count==1,"Start again preserves lists and resets current plan progress");
        restart.Close();await Wait(()=>!restart.IsVisible);
    }
}
