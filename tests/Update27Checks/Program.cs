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
using System.Net;

static class PlanChecks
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
            dc.DrawRectangle((Brush)view.FindResource(name=="editor"?"AppBackground":"AppSurface"),null,new Rect(0,0,width+24,height+24));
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

    static readonly string root=Path.Combine(Path.GetTempPath(),"ServiceCenterPlan-"+Guid.NewGuid().ToString("N"));
    static void Check(bool ok,string name){if(!ok)throw new Exception(name);Console.WriteLine("PASS "+name);}
    [STAThread]static int Main()
    {
        var app=new Application{ShutdownMode=ShutdownMode.OnExplicitShutdown};
        Exception? failure=null;
        app.Startup+=async(_,_)=>{
            try{Directory.CreateDirectory(root);Model();await Network();}
            catch(Exception ex){failure=ex;}
            finally{PresentationLoader.CleanProfile();app.Shutdown();}
        };
        app.Run();
        if(failure!=null){Console.Error.WriteLine(failure);return 1;}
        Console.WriteLine("UPDATE 0.27.0 CHECKS PASSED");return 0;
    }

    static void Model()
    {
        var store=new StateStore(Path.Combine(root,"model"));
        var state=store.Load();state.SongQueue.Add("queue.pptx");
        Check(!state.PlanMode&&state.ActivePlan==null&&state.Plans.Count==0,"Default and existing queues have no implicit plan");
        var template=ServicePlans.Examples(false)[0];
        var first=ServicePlans.Create(state,"Воскресенье",template);
        var step=first.Steps[0];step.Note="Приватно";step.Done=true;first.Current=step.Id;
        var item=new MaterialItem{Title="Зарегистрироваться",Body="В субботу в 11",Kind=MaterialKind.Announcement};
        step.Items.Add(item);step.Items.Add(new(){Kind=MaterialKind.Note,Title="Лично",Body="Проверить"});
        var saved=ServicePlans.Create(state,"Мой шаблон",first,true);
        var copy=ServicePlans.Create(state,"Воскресенье",saved);
        Check(copy.Name=="Воскресенье (2)"&&!copy.Steps[0].Done&&copy.Current==null&&copy.Steps[0].Id!=step.Id,"New, named and built-in templates reset progress and IDs");
        item.Title="Новое имя";Check(copy.Steps[0].Items[0].Title=="Зарегистрироваться"&&saved.Steps[0].Note==step.Note,"Copies keep separate content");
        ServicePlans.Move(first.Steps,step,2);ServicePlans.MoveItem(step,item,1);
        Check(ServicePlans.Current(first)==step&&first.Steps[2]==step&&step.Position==1&&step.Items[1]==item,"Reorder preserves current item and step");
        state.PlanMode=true;state.ActivePlan=first.Id;store.Save(state);
        var loaded=store.Load();var current=ServicePlans.Current(ServicePlans.Active(loaded)!)!;
        Check(loaded.PlanMode&&current.Done&&current.Note==step.Note&&current.Position==1&&loaded.SongQueue.Single()=="queue.pptx","Restored plan, progress, notes and unrelated queue");
        ServicePlans.RemoveItem(current,current.Items[0]);Check(current.Position==0&&current.Items.Single().Title==item.Title,"Remove attachment");
        ServicePlans.Reset(first);Check(!step.Done&&first.Current==null&&step.Position==0,"Reset only progress");
        var bad=new PlanPacket(Guid.NewGuid(),"Заголовок",[new("Пункт","",[new(1,"Неверный индекс")])],[]);
        try{bad.Validate();throw new Exception("Unsafe index");}catch(InvalidDataException){}
        var broken=new PlanPacket(Guid.NewGuid(),"Стр",[new("Пункт","",[new(0,"Музыка")])],[new(Guid.NewGuid(),MaterialKind.Music,"Музыка","bad.wav",1,new string('f',64))]);
        try{broken.Validate();throw new Exception("Audio accepted");}catch(InvalidDataException){}
        Check(true,"Invalid references and forbidden types rejected");
    }
    static void Dialog(MainWindow owner,Action trigger,Action<Window> edit)
    {
        Exception? error=null;bool entered=false;
        owner.Dispatcher.BeginInvoke(DispatcherPriority.ApplicationIdle,new Action(()=>{
            var dialog=owner.OwnedWindows.OfType<Window>().FirstOrDefault(w=>w.IsVisible);
            try{
                if(dialog==null)throw new Exception("Missing dialog");
                entered=true;edit(dialog);
            }catch(Exception e){error=e;}
            finally{if(dialog?.IsVisible==true)dialog.Close();}
        }));
        trigger();if(error!=null)throw error;if(!entered)throw new Exception("Dialog did not open");
    }
    static async Task Network()
    {
        var leftStore=new StateStore(Path.Combine(root,"left"));
        var rightStore=new StateStore(Path.Combine(root,"right"));
        MainWindow Open(StateStore store,bool primary)
        {
            store.Save(new AppState{ComparisonPrimary=primary,OutputDevice="__TEST_NO_DISPLAY__",WindowState="Normal",
                PrepareLibrary=false,TelegramAutoConnect=false,Width=1920,Height=1032,SongExportDirectory=Path.Combine(store.DirectoryPath,"results")});
            var w=new MainWindow(store){Left=-24000,Top=-25000,ShowActivated=false,ShowInTaskbar=false,OutputDisplays=()=>[]};
            w.Show();return w;
        }
        var left=Open(leftStore,true);var right=Open(rightStore,false);await Task.Delay(250);
        T FindTag<T>(Window w,string tag)where T:FrameworkElement
        {w.UpdateLayout();return Find<T>(w).FirstOrDefault(c=>Equals(c.Tag,tag))??throw new Exception(tag);}
        foreach(var w in new[]{left,right}){Invoke(w,"Settings");Invoke(w,"SelectSettingsCategory","comparison");w.UpdateLayout();}
        var listener=new System.Net.Sockets.TcpListener(IPAddress.Loopback,0);
        listener.Start();int port=((IPEndPoint)listener.LocalEndpoint).Port;listener.Stop();
        FindTag<ComboBox>(left,"ComparisonIP").SelectedItem="127.0.0.1";FindTag<TextBox>(left,"ComparisonPort").Text=port.ToString();
        Click(FindTag<Button>(left,"StartComparison"));await Wait(()=>FindTag<TextBox>(left,"ComparisonCode").Text.Length>10);
        string code=FindTag<TextBox>(left,"ComparisonCode").Text;
        FindTag<TextBox>(right,"RemoteComparisonCode").Text=code;
        Click(FindTag<Button>(right,"StartComparison"));
        await Wait(()=>Get<MaterialChannel>(left,"materialChannel")?.Connected==true&&Get<MaterialChannel>(right,"materialChannel")?.Connected==true);
        Render(Get<ContentControl>(left,"center"),"transfer-27");
        var a=Get<AppState>(left,"state");var b=Get<AppState>(right,"state");
        Invoke(left,"Presenter");Invoke(right,"Presenter");Click(FindTag<Button>(left,"PlanTab"));
        Check(a.PlanMode&&a.ActivePlan==null,"Switch to an empty plan panel");
        void Save(Window dialog)=>Click(FindTag<Button>(dialog,"PlanAccept"));
        Dialog(left,()=>Click(FindTag<Button>(left,"NewPlan")),d=>{
            FindTag<ComboBox>(d,"PlanTemplates").SelectedIndex=1;
            FindTag<TextBox>(d,"PlanName").Text="Воскресное служение";Save(d);
        });
        var plan=ServicePlans.Active(a)!;
        Check(plan.Steps.Count==8,"Create plan in UI from Sunday template");
        Dialog(left,()=>Click(FindTag<Button>(left,"NewStep")),d=>{
            FindTag<TextBox>(d,"StepTitle").Text="Благословение";
            FindTag<TextBox>(d,"StepNote").Text="Попросить пастора";Save(d);
        });
        Check(plan.Steps.Last().Note=="Попросить пастора","Add step and operator note");
        string Song(string directory,bool key)
        {
            string dir=Path.Combine(a.SongExportDirectory!,directory);Directory.CreateDirectory(dir);
            string file=Path.Combine(dir,"О благодать.pptx");
            using var deck=new SongDeck(SongTemplate.Default(key));deck.Save(file,new SongText([new SongPart("",["Свет и радость","Наша песня"],0)]),default);return file;
        }
        string hall=Song("Зал",false),chroma=Song("Хромакей",true);
        var music=Path.Combine(root,"Тихий вечер.wav");
        using(var silence=new NAudio.Wave.WaveFileWriter(music,new NAudio.Wave.WaveFormat(44100,16,2)))silence.Write(new byte[44100*4],0,44100*4);
        var video=ServicePlans.FileItem(Path.Combine(AppContext.BaseDirectory,"bars.mp4"));
        var picture=ServicePlans.FileItem(Path.Combine(AppContext.BaseDirectory,"bible.png"));
        var song=ServicePlans.FileItem(hall);
        var announcement=new MaterialItem{Kind=MaterialKind.Announcement,Title="Встреча",Body="Встреча в воскресенье"};
        var note=new MaterialItem{Kind=MaterialKind.Note,Title="Режиссёр",Body="Заметка лично оператору"};
        var scripture=new MaterialItem{Kind=MaterialKind.Scripture,Title="Бытие 1:1",Translation="test",Places=[new("1",1,1)],
            ReceivedVerses=[new("Бытие 1:1","В начале сотворил Бог небо и землю.")]};
        a.SongQueue.Add(hall);a.Materials.Add(announcement);Invoke(left,"RefreshLibrary");
        var materials=Get<ListBox>(left,"materialList");materials.SelectedIndex=0;
        var menu=new ContextMenu();Invoke(left,"MaterialMenu",menu);
        menu.Items.OfType<MenuItem>().Single(m=>Equals(m.Tag,"AddToPlan")).RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
        Check(plan.Steps.Count==10&&plan.Steps[^1].Items.Single().Body==announcement.Body,"Bottom material menu creates a step");
        Invoke(left,"AddToPlan",new MaterialItem[]{song,picture},plan.Steps[2]);
        Check(plan.Steps[2].Items.Count==2,"Multiple materials in one step");
        picture.Title="Приветственная заставка";
        plan.Steps[2].Items[1].Title="Текст припева";
        plan.Steps[0].Items.Add(ServicePlans.FileItem(music));plan.Steps[1].Items.Add(picture);
        plan.Steps[2].Note="Второй куплет повторить";plan.Steps[3].Items.Add(scripture);
        plan.Steps[4].Items.Add(note);plan.Steps[5].Items.Add(video);
        var output=Get<OutputController>(left,"output");a.OutputDevice="";
        output.Send([1,2,3],4,9);
        Click(FindTag<Button>(left,"PlanNext"));
        Check(plan.Current==plan.Steps[0].Id&&a.MusicTrack==music&&!Get<MusicEngine>(left,"music").IsPlaying,"Music selected, not played");
        Click(FindTag<Button>(left,"PlanNext"));
        Check(Get<string>(left,"presentationTitle")==picture.Title,"Next previews an image");
        plan.Steps[0].Done=plan.Steps[1].Done=true;
        Click(FindTag<Button>(left,"PlanNext"));await Wait(()=>a.OpenSong==hall);
        var pane=Get<Border>(left,"queueFrame");
        Render(pane,"plan");
        Dialog(left,()=>Click(Find<Border>(pane).Where(x=>Equals(x.Tag,plan.Steps[2].Id)).SelectMany(x=>Find<Button>(x)).Single(x=>Equals(x.Tag,"EditStep"))),d=>{
            Render((FrameworkElement)d.Content,"plan-step");FindTag<TextBox>(d,"StepNote").Text="Отмена";d.Close();
        });
        Check(plan.Steps[2].Note!="Отмена","Cancelling step edit leaves notes intact");
        Click(FindTag<Button>(left,"PlanNext"));
        Check(a.OpenSong==null&&Get<string>(left,"presentationTitle")==scripture.Title,"Preview scripture without installed translation");
        Click(FindTag<Button>(left,"PlanNext"));
        Check(Get<ContentControl>(left,"center").Content is FrameworkElement{Tag:"PrivateNote"},"Note stays on operator display");
        Click(FindTag<Button>(left,"PlanNext"));
        Check(a.VideoIndex==0&&Get<VideoSession>(left,"video").Playing==false,"Video preview without Play");
        Check(output.Live&&output.LiveSlide==4&&output.LiveTotal==9,"Preview preserves previously live slide");
        output.Clear();
        Click(FindTag<Button>(left,"SongsTab"));Click(FindTag<Button>(left,"PlanTab"));
        Check(plan.Current==plan.Steps[5].Id&&a.SongQueue.Single()==hall,"Switching views preserves queue and current step");
        var other=ServicePlans.Create(b,plan.Name);b.SongQueue.Add("other.pptx");
        Invoke(right,"ChoosePlanMode",true);
        var channel=Get<MaterialChannel>(left,"materialChannel");
        Check(channel.SupportsPlans&&Get<MaterialChannel>(right,"materialChannel").SupportsPlans,"Both peers negotiated manual plan transfer");
        Dialog(left,()=>Click(FindTag<Button>(left,"SendPlan")),d=>{
            Render((FrameworkElement)d.Content,"plan-send");
            Check(FindTag<CheckBox>(d,"SendPlanNotes").IsChecked==false,"Operator notes excluded by default");Save(d);
        });
        await Wait(()=>b.Plans.Count==2&&!Get<bool>(left,"sendingPlan"));
        var received=b.Plans.Last();
        Check(received.Name==plan.Name+" (2)"&&received.Steps.Count==plan.Steps.Count&&b.ActivePlan==other.Id&&
            received.Current==null&&received.Steps.All(s=>!s.Done&&s.Note==""),"Received plan never overrides current service");
        Check(received.Steps[0].Items.Count==0&&received.Steps[4].Items.Count==0&&
            received.Steps[2].Items.Count==2&&received.Steps[3].Items.Single().ReceivedVerses!.Single().Text.Contains("Бог"),"Music and notes excluded, scripture kept");
        Check(File.ReadAllBytes(received.Steps[2].Items[0].Source).SequenceEqual(File.ReadAllBytes(chroma))&&
            received.Steps[2].Items[1].Source==received.Steps[1].Items[0].Source&&received.Steps[2].Items[1].Title=="Текст припева","Matched chroma deck and reused picture, preserving individual captions");
        Check(!File.ReadAllText(rightStore.FilePath).Contains("Тихий вечер")&&!Directory.EnumerateFiles(Path.Combine(rightStore.DirectoryPath,"materials"),"*.wav",SearchOption.AllDirectories).Any(),"No music paths or audio sent");
        var reverse=PlanDraft.Prepare(new ServicePlan{Name="Ответ",Steps=[new(){Title="Заставка",Note="Для второго оператора",Items=[note]}]},
            b,true,ServicePlans.Copy);
        await Get<MaterialChannel>(right,"materialChannel").SendPlan(reverse,default);
        Check(a.Plans.Last().Steps.Single().Note=="Для второго оператора"&&a.Plans.Last().Steps.Single().Items.Single().Body==note.Body,"Reverse transfer and opt-in notes");
        Check(!Get<OutputController>(left,"output").Live&&!Get<OutputController>(right,"output").Live&&b.SongQueue.Single()=="other.pptx","No projection, playback or queue changes on receipt");
        await (Task)Invoke(right,"CloseComparison")!;
        left.Close();right.Close();await Wait(()=>!left.IsVisible&&!right.IsVisible);
        var restart=leftStore.Load();
        Check(restart.PlanMode&&ServicePlans.Active(restart)!.Current==plan.Current&&rightStore.Load().Plans.Count==2,"Copies and local position survive restart");
        var restored=new MainWindow(leftStore){Left=-24000,Top=-25000,ShowActivated=false,ShowInTaskbar=false,OutputDisplays=()=>[]};
        restored.Show();await Task.Delay(180);restored.UpdateLayout();
        Check(FindTag<Button>(restored,"PlanNext").IsEnabled&&!Get<OutputController>(restored,"output").Live,"Restart restores panel without starting output");
        restored.Close();
    }
}
