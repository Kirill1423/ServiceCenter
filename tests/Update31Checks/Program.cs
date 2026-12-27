// SPDX-License-Identifier: GPL-3.0-only
using System.IO;
using System.Reflection;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using ServiceCenter;

static class SetupChecks
{
    static readonly string root=Path.Combine(Path.GetTempPath(),"SetupCheck-"+Guid.NewGuid().ToString("N"));
    static readonly DisplayInfo main=new("Operator",0,0,1920,1080,true);
    static readonly DisplayInfo second=new("HDMI",1920,0,1920,1080,false);
    static void Verify(bool ok,string label)
    {
        if(!ok)throw new Exception(label);
        Console.WriteLine("PASS "+label);
    }
    static IEnumerable<T> Find<T>(DependencyObject parent) where T:DependencyObject
    {
        if(parent is T target)yield return target;
        for(int i=0;i<VisualTreeHelper.GetChildrenCount(parent);i++)
            foreach(var child in Find<T>(VisualTreeHelper.GetChild(parent,i)))yield return child;
    }
    static T Get<T>(Window w,string tag) where T:FrameworkElement
    {
        w.UpdateLayout();return Find<T>(w).FirstOrDefault(x=>Equals(x.Tag,tag))??throw new Exception("Missing "+tag);
    }
    static void Click(Window w,string tag)=>Get<Button>(w,tag).RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
    static void Snapshot(SetupWizard w,string name)
    {
        if(Environment.GetEnvironmentVariable("SERVICECENTER_TEST_VIEWS") is not {} folder)return;
        w.UpdateLayout();
        var view=(FrameworkElement)w.Content;
        var img=new RenderTargetBitmap((int)view.ActualWidth+56,(int)view.ActualHeight+36,96,96,PixelFormats.Pbgra32);
        var picture=new DrawingVisual();
        using(var dc=picture.RenderOpen())
        {
            dc.DrawRectangle(w.Background,null,new Rect(0,0,img.PixelWidth,img.PixelHeight));
            dc.DrawRectangle(new VisualBrush(view),null,new Rect(28,18,view.ActualWidth,view.ActualHeight));
        }
        img.Render(picture);
        var png=new PngBitmapEncoder();png.Frames.Add(BitmapFrame.Create(img));
        Directory.CreateDirectory(folder);
        using var file=File.Create(Path.Combine(folder,name+".png"));png.Save(file);
    }
    static void Drive(Action start,Action<SetupWizard> test)
    {
        Exception? failure=null;
        var app=Application.Current;
        app.Dispatcher.BeginInvoke(DispatcherPriority.ApplicationIdle,new Action(()=>{
            var w=app.Windows.OfType<SetupWizard>().Single();
            try
            {
                w.Left=-20000;w.Top=-20000;
                test(w);
                if(w.IsVisible)throw new Exception("Dialog did not close");
            }
            catch(Exception e){failure=e;if(w.IsVisible)w.Close();}
        }));
        start();
        if(failure!=null)throw failure;
    }

    static void First()
    {
        var store=new StateStore(Path.Combine(root,"first"));
        Verify(store.IsFirstRun,"Empty profile opens setup");
        Drive(()=>SetupWizard.Start(store),w=>w.Close());
        Verify(store.IsFirstRun,"Closing before confirmation saves nothing");
        var songs=Directory.CreateDirectory(Path.Combine(root,"Songs")).FullName;
        Drive(()=>SetupWizard.Start(store),w=>{
            Get<TextBox>(w,"ComputerName").Text="Зал";
            Snapshot(w,"01-role");
            Get<TextBox>(w,"ComputerName").Text=" ";
            Click(w,"Next");
            Verify(Get<TextBlock>(w,"SetupError").Visibility==Visibility.Visible,"Reject empty name");
            Get<TextBox>(w,"ComputerName").Text="Трансляція";
            Click(w,"Language-uk");Click(w,"Role-Secondary");
            Verify(w.Title=="SINAI · Початкове налаштування"&&Get<TextBox>(w,"ComputerName").Text=="Трансляція","Language switch keeps draft");
            Click(w,"Next");
            Verify(Get<ComboBox>(w,"SetupProfile").SelectedIndex==2,"Second computer suggests chroma");
            Verify(((Canvas)Get<Viewbox>(w,"SetupPreview").Child).Children.OfType<Border>().Any(b=>Equals(b.Tag,"CaptionBand")),"Preview renders real lower third");
            var output=Get<ComboBox>(w,"SetupDisplay");output.SelectedIndex=1;
            Snapshot(w,"02-display");
            w.AddFolders([songs,songs.ToUpperInvariant()]);
            Click(w,"RemoveFolder");
            w.AddFolders([songs]);
            Click(w,"Next");
            var toggle=Get<CheckBox>(w,"StartupCheck");toggle.IsChecked=false;toggle.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
            Click(w,"Back");Click(w,"Back");
            Verify(!File.Exists(store.FilePath),"No writes while navigating");
            Click(w,"Next");Click(w,"Next");Click(w,"Next");
        });
        var state=store.Load();
        Verify(!store.IsFirstRun&&!state.Standalone&&!state.ComparisonPrimary&&state.Language=="uk"&&state.ComputerName=="Трансляція","Role, language and name persist");
        Verify(state.ActiveProjection.LowerThird&&state.OutputColor=="#00B050"&&state.Roots.SequenceEqual(new[]{songs})&&!state.CheckUpdatesAtStartup,"Independent chroma, folders and update checks");
        Verify(!state.AutoSelectOutput&&ComputerSetup.ResolveDisplay(state,[main,second])==null,"Preview only remains off after restart");
        Verify(state.Categories[0].Name=="Розклад","Ukrainian defaults");
        var other=new StateStore(Path.Combine(root,"skip"));
        Drive(()=>SetupWizard.Start(other),w=>{Click(w,"Role-Secondary");Click(w,"Skip");});
        var skip=other.Load();
        Verify(skip.Standalone&&skip.ComparisonPrimary&&!skip.AutoSelectOutput&&!skip.ActiveProjection.LowerThird,"Skip starts standalone preview without applying draft role");
    }
    static void Devices()
    {
        var store=new StateStore(Path.Combine(root,"devices"));
        var state=store.Load();
        Verify(ComputerSetup.ResolveDisplay(state,[main])==null&&ComputerSetup.ResolveDisplay(state,[main,second])==second,"Automatic selection excludes operator monitor");
        var screens=new List<DisplayInfo>{main,second};
        int saves=0;
        var dialog=new SetupWizard(state,true,()=>screens,d=>{
            if(++saves==1)throw new IOException("Test error");
            d.Save(state,store);return Task.CompletedTask;
        });
        Drive(()=>dialog.ShowDialog(),w=>{
            Get<TextBox>(w,"ComputerName").Text="Оператор";
            Click(w,"Role-Secondary");Click(w,"Next");
            var list=Get<ComboBox>(w,"SetupDisplay");
            Verify(list.Items.Count==3,"Only external screens plus automatic and preview modes");
            list.SelectedIndex=2;
            Get<ComboBox>(w,"SetupProfile").SelectedIndex=1;
            Verify(!((Canvas)Get<Viewbox>(w,"SetupPreview").Child).Children.OfType<Border>().Any(b=>Equals(b.Tag,"CaptionBand")),"Changing profile refreshes example");
            Snapshot(w,"02-hall");
            Click(w,"Back");Click(w,"Next");Click(w,"Next");
            Snapshot(w,"03-review");
            screens.Remove(second);Click(w,"Next");
            Verify(saves==0&&Get<TextBlock>(w,"SetupError").Visibility==Visibility.Visible,"Unplugged display cannot be assigned");
            Get<ComboBox>(w,"SetupDisplay").SelectedIndex=1;
            Click(w,"Next");Click(w,"Next");
            Verify(w.IsVisible&&store.IsFirstRun&&Get<TextBlock>(w,"SetupError").Text.Contains("Test error"),"Retry on failed save");
            Click(w,"Next");
        });
        Verify(!state.ComparisonPrimary&&!state.ActiveProjection.LowerThird,"Explicit hall profile retained on secondary");
        state.OutputDevice="HDMI";state.AutoSelectOutput=false;
        Verify(ComputerSetup.ResolveDisplay(state,[main,second])==second&&ComputerSetup.ResolveDisplay(state,[second with{Primary=true}])==null,"Never fall back from missing display to operator");
        var broken=new StateStore(Path.Combine(root,"broken"));
        Directory.CreateDirectory(broken.FilePath+".tmp");
        var before=ComputerSetup.From(state);
        try{(before with{Name="bad",Role=ComputerRole.Primary}).Save(state,broken);throw new Exception("Expected save failure");}
        catch(UnauthorizedAccessException){}
        Verify(state.ComputerName==before.Name&&!state.ComparisonPrimary,"Disk error leaves current role and name intact");
    }
    static async Task Existing()
    {
        var store=new StateStore(Path.Combine(root,"existing"));
        File.WriteAllText(store.FilePath+".bak","{\"ComparisonPrimary\":false,\"OutputDevice\":\"missing\"}");
        Verify(!store.IsFirstRun&&!store.Load().ComparisonPrimary,"Backup profile bypasses first launch");
        File.Copy(store.FilePath+".bak",store.FilePath);
        var state=store.Load();
        var custom=state.ActiveProjection;
        custom.Name="Custom";custom.IdleColor="#010203";custom.Activate(state);
        state.SongQueue.Add("song.pptx");state.SongTracks["song.pptx"]="sound.wav";state.TelegramAutoConnect=false;
        state.AssistantPort=45123;state.SpeechPort=45124;state.WindowState="Normal";state.SettingsCategory="general";
        state.ComputerName="Operator";store.Save(state);
        var window=new MainWindow(store){Left=-21000,Top=-21000,ShowActivated=false,ShowInTaskbar=false,Width=1920,Height=1080,OutputDisplays=()=>[main]};
        window.Show();await Task.Delay(250);
        typeof(MainWindow).GetMethod("Settings",BindingFlags.Instance|BindingFlags.NonPublic)!.Invoke(window,null);
        Drive(()=>Click(window,"OpenComputerSetup"),w=>{Click(w,"Role-Primary");Click(w,"Cancel");});
        window.UpdateLayout();
        Verify(!store.Load().ComparisonPrimary,"Cancel in settings leaves existing profile alone");
        Drive(()=>Click(window,"OpenComputerSetup"),w=>{
            Click(w,"Role-Standalone");Click(w,"Next");Click(w,"Next");Click(w,"Next");
        });
        var updated=store.Load();
        Verify(updated.Standalone&&updated.ActiveProjection.Name=="Custom"&&updated.OutputDevice=="missing"&&updated.OutputColor=="#010203","Preserve custom profile and disconnected monitor");
        Verify(updated.SongTracks["song.pptx"]=="sound.wav"&&updated.SongQueue.Count==1&&updated.SpeechPort==45124&&updated.AssistantPort==45123,"Preserve queue, music and network configuration");
        Click(window,"SettingsCategory:comparison");
        var role=Get<ComboBox>(window,"ComparisonRole");
        Verify(role.SelectedIndex==2&&!Get<Button>(window,"StartComparison").IsEnabled,"Standalone disables pairing");
        role.SelectedIndex=1;Click(window,"SaveComparisonSettings");
        Verify(!store.Load().Standalone&&!store.Load().ComparisonPrimary,"Comparison settings update computer role");
        window.Close();await Task.Delay(250);
    }
    [STAThread]static int Main()
    {
        var app=new Application{ShutdownMode=ShutdownMode.OnExplicitShutdown};
        MainWindow.EnsureDesignResources(app);
        Exception? failure=null;
        app.Startup+=async(_,_)=>{
            try{First();Devices();await Existing();}
            catch(Exception e){failure=e;}
            finally{app.Shutdown();}
        };
        app.Run();
        if(failure!=null){Console.Error.WriteLine(failure);return 1;}
        Console.WriteLine("UPDATE 0.31.0 CHECKS PASSED");return 0;
    }
}
