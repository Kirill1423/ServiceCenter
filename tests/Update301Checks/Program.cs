// SPDX-License-Identifier: GPL-3.0-only
using System.IO;
using System.Net;
using System.Net.Http;
using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Microsoft.Data.Sqlite;
using ServiceCenter;
using ServiceCenter.Updates;

static class Checks
{
    static void Check(bool value,string label){if(!value)throw new Exception(label);Console.WriteLine("PASS "+label);}
    static readonly string Root=Path.Combine(Path.GetTempPath(),"UpdateChecks-"+Guid.NewGuid().ToString("N"));
    static readonly byte[] sample=Encoding.UTF8.GetBytes("Not an executable. Test only.");
    static readonly string hash=Convert.ToHexString(SHA256.HashData(sample));
    static readonly RSA sign=RSA.Create(2048);
    static string Key=>Convert.ToBase64String(sign.ExportSubjectPublicKeyInfo());
    static string Packet(string number,bool preview=false)
    {
        var data=JsonSerializer.SerializeToUtf8Bytes(new{Number=number,Preview=preview,Size=sample.Length,Sha256=hash,Ru="Исправления и улучшения",Uk="Виправлення й поліпшення"});
        return Convert.ToBase64String(data)+"."+Convert.ToBase64String(sign.SignData(data,HashAlgorithmName.SHA256,RSASignaturePadding.Pkcs1));
    }
    static object Release(string number,bool preview=false,bool wrong=false)
    {
        string packet=Packet(number,preview);
        var r=ReleaseTicket.Read(packet,Key);
        return new{draft=false,tag_name=r.Tag,prerelease=preview,body="Example\n"+ReleaseFeed.Marker+packet+" -->",
            assets=new[]{new{name=r.FileName,size=r.Size,browser_download_url=wrong?"https://example.invalid/other.exe":r.Url.AbsoluteUri}}};
    }
    sealed class Handler:HttpMessageHandler
    {
        internal byte[] json=JsonSerializer.SerializeToUtf8Bytes(new[]{Release("0.29.0"),Release("0.30.0"),Release("2.0.0",true),Release("1.0.0")});
        internal byte[] payload=sample;
        internal bool redirect,delay;
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage req,CancellationToken token)
        {
            if(delay)await Task.Delay(60000,token);
            if(redirect)return new HttpResponseMessage(HttpStatusCode.Redirect){Headers={Location=new Uri("https://example.invalid/file.exe")}};
            return new HttpResponseMessage(HttpStatusCode.OK){Content=new ByteArrayContent(req.RequestUri!.Host=="api.github.com"?json:payload)};
        }
    }
    static async Task Reject(Func<Task> action,string label)
    {
        try{await action();throw new Exception(label);}
        catch(Exception e)when(e is CryptographicException or InvalidDataException or OperationCanceledException or FormatException){Console.WriteLine("PASS rejected "+label);}
    }
    sealed class ProgressReport:IProgress<TransferStatus>
    {
        public TransferStatus? Last;
        public void Report(TransferStatus next)=>Last=next;
    }
    static async Task Logic()
    {
        var handler=new Handler();
        using var http=new HttpClient(handler);
        var feed=new ReleaseFeed(http,Key);
        var page=await feed.Check(default);
        var stable=ReleaseFeed.Choose(page,new Version("0.30.1"),false);
        var both=ReleaseFeed.Choose(page,new Version("0.30.1"),true);
        Check(stable.Upgrade?.Ticket.Number=="1.0.0"&&stable.Previous?.Ticket.Number=="0.30.0","Stable ignores prereleases and finds closest earlier release");
        Check(both.Upgrade?.Ticket.Number=="2.0.0","Opt-in preview channel");
        Check(ReleaseFeed.Choose(page,new Version("0.29.0"),false).Previous==null,"No rollback before first release");
        Check(ReleaseFeed.Choose(page,new Version("1.0.0"),false).Upgrade==null,"No reinstall of current release");
        var item=stable.Upgrade!;
        await Reject(()=>Task.FromResult(ReleaseTicket.Read(item.Packet)),"untrusted signing key");
        await Reject(()=>Task.FromResult(ReleaseTicket.Read(Packet("1.2.3.4"),Key)),"invalid version");
        await Reject(()=>Task.FromResult(ReleaseTicket.Read(Packet("2.0.0").Split('.')[0]+"."+item.Packet.Split('.')[1],Key)),"swapped signature");
        var report=new ProgressReport();
        string dest=Path.Combine(Root,"transfer");
        var path=await feed.Download(item,dest,report,default);
        Check(File.ReadAllBytes(path).SequenceEqual(sample)&&report.Last is {Speed:>0} progress&&progress.Done==progress.Total&&progress.Remaining==TimeSpan.Zero,"Verified download and progress");
        string fail=Path.Combine(Root,"bad");
        handler.payload=sample.Reverse().ToArray();
        await Reject(()=>feed.Download(item,fail,report,default),"same size but different SHA-256");
        handler.payload=[1,2,3];
        await Reject(()=>feed.Download(item,fail,report,default),"short download");
        handler.redirect=true;
        await Reject(()=>feed.Download(item,fail,report,default),"unexpected redirect");
        handler.redirect=false;handler.delay=true;
        using var cancel=new CancellationTokenSource(100);
        await Reject(()=>feed.Download(item,fail,report,cancel.Token),"cancelled download");
        Check(!Directory.EnumerateFiles(fail).Any(),"No failed installer kept");
        handler.delay=false;handler.json=JsonSerializer.SerializeToUtf8Bytes(new[]{Release("1.0.0",wrong:true)});
        await Reject(()=>feed.Check(default),"foreign asset");
        string profile=Path.Combine(Root,"backup");
        var store=new StateStore(profile);store.Save(new AppState{Language="uk",PreviewUpdates=true});
        File.WriteAllText(Path.Combine(profile,"jarvis.dpapi"),"synthetic");
        using var c=new SqliteConnection("Data Source="+Path.Combine(profile,"library.db"));c.Open();
        using var cmd=c.CreateCommand();
        cmd.CommandText="PRAGMA journal_mode=WAL; CREATE TABLE test (name TEXT); INSERT INTO test VALUES('song');";cmd.ExecuteNonQuery();
        var backup=UpdateBackup.Save(profile,BuildInfo.Version,default);
        using var copy=new SqliteConnection("Data Source="+Path.Combine(backup,"library.db"));copy.Open();
        using var read=copy.CreateCommand();read.CommandText="SELECT name FROM test";
        Check((string?)read.ExecuteScalar()=="song"&&File.Exists(Path.Combine(backup,"complete.txt")),"SQLite snapshot with active WAL");
        Check(new StateStore(backup).Load().PreviewUpdates&&File.ReadAllText(Path.Combine(backup,"jarvis.dpapi"))=="synthetic","Saved settings and encrypted memory file");
        File.WriteAllText(Path.Combine(profile,"bible.db"),"broken");
        try{UpdateBackup.Save(profile,BuildInfo.Version,default);throw new Exception("Backup accepted corrupted database");}
        catch(SqliteException){Check(Directory.GetFiles(Path.Combine(profile,"backups"),"complete.txt",SearchOption.AllDirectories).Length==1,"Backup failure blocks installation");}
    }
    static T Field<T>(MainWindow w,string name)=>(T)typeof(MainWindow).GetField(name,BindingFlags.Instance|BindingFlags.NonPublic)!.GetValue(w)!;
    static IEnumerable<T> Find<T>(DependencyObject parent) where T:DependencyObject
    {
        if(parent is T target)yield return target;
        for(int i=0;i<VisualTreeHelper.GetChildrenCount(parent);i++)foreach(var child in Find<T>(VisualTreeHelper.GetChild(parent,i)))yield return child;
    }
    static async Task Ui()
    {
        var profile=new StateStore(Path.Combine(Root,"ui"));
        var a=profile.Load();a.TelegramAutoConnect=false;a.OutputDevice="TEST";a.PrepareLibrary=false;a.WindowState="Normal";a.SettingsCategory="updates";profile.Save(a);
        var handler=new Handler();
        using var http=new HttpClient(handler);
        var w=new MainWindow(profile){Top=-21000,Left=-21000,ShowActivated=false,ShowInTaskbar=false,Width=1920,Height=1080,OutputDisplays=()=>[],Updates=new ReleaseFeed(http,Key)};
        w.Show();await Task.Delay(250);
        typeof(MainWindow).GetMethod("Settings",BindingFlags.Instance|BindingFlags.NonPublic)!.Invoke(w,null);
        await w.CheckForUpdates();w.UpdateLayout();
        Button Button(string tag){w.UpdateLayout();return Find<Button>(w).First(b=>Equals(b.Tag,tag));}
        void Click(string tag)=>Button(tag).RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Button.ClickEvent));
        Check(Button("InstallVersion").Content.ToString()!.Contains("1.0.0")&&Button("RollbackVersion").Content.ToString()!.Contains("0.30.0"),"Settings show download and rollback actions");
        Check(Find<System.Windows.Shapes.Ellipse>(w).Any(x=>Equals(x.Tag,"UpdateAvailable")),"Title indicator");
        Click("PreviewChannel");
        Check(profile.Load().PreviewUpdates&&Button("InstallVersion").Content.ToString()!.Contains("2.0.0"),"Channel change is persisted");
        var auto=Find<CheckBox>(w).First(b=>Equals(b.Tag,"StartupUpdateCheck"));
        Check(auto.IsChecked==true&&Directory.Exists(Path.Combine(profile.DirectoryPath,"updates"))==false,"No automatic download");
        if(Environment.GetEnvironmentVariable("SERVICECENTER_TEST_VIEWS") is {} folder)
        {
            Directory.CreateDirectory(folder);
            var view=Field<StackPanel>(w,"settingsRoot");
            var bitmap=new RenderTargetBitmap((int)view.ActualWidth,(int)view.ActualHeight,96,96,PixelFormats.Pbgra32);
            var art=new DrawingVisual();
            using(var dc=art.RenderOpen()){dc.DrawRectangle(new SolidColorBrush(Color.FromRgb(18,26,36)),null,new Rect(view.RenderSize));dc.DrawRectangle(new VisualBrush(view),null,new Rect(view.RenderSize));}
            bitmap.Render(art);var png=new PngBitmapEncoder();png.Frames.Add(BitmapFrame.Create(bitmap));
            using var file=File.Create(Path.Combine(folder,"updates.png"));png.Save(file);
        }
        Field<AppState>(w,"state").Language="uk";
        Click("StableChannel");Check(Button("CheckUpdates").Content.ToString()!.Contains("Перевірити")&&Find<TextBlock>(w).Any(t=>t.Text.Contains("Виправлення")),"Ukrainian controls and notes");
        handler.delay=true;
        var pending=w.CheckForUpdates();Click("CancelUpdate");await pending;
        Check(Button("CheckUpdates").IsEnabled,"Cancellation restores UI");
        w.Close();await Task.Delay(250);
    }
    [STAThread]static int Main(string[] args)
    {
        if(args is ["--verify",var packet,var installer])
        {
            var release=ReleaseTicket.Read(File.ReadAllText(packet).Trim());
            using var stream=File.OpenRead(installer);
            release.Verify(stream,default).GetAwaiter().GetResult();
            Check(release.Number==BuildInfo.Version&&release.FileName==Path.GetFileName(installer),"Signed installer "+release.Number);
            return 0;
        }
        if(args.Contains("--live"))return Live(args.Contains("--download")).GetAwaiter().GetResult();
        var app=new Application{ShutdownMode=ShutdownMode.OnExplicitShutdown};Exception? error=null;
        app.Startup+=async(_,_)=>{try{await Logic();await Ui();}catch(Exception e){error=e;}finally{PresentationLoader.CleanProfile();app.Shutdown();}};
        app.Run();if(error!=null){Console.Error.WriteLine(error);return 1;}Console.WriteLine("UPDATE 0.30.1 CHECKS PASSED");return 0;
    }
    static async Task<int> Live(bool download)
    {
        var items=await new ReleaseFeed().Check(default);
        foreach(var r in items)Console.WriteLine(r.Ticket.Number+" · "+r.Ticket.Size);
        var current=items.FirstOrDefault(i=>i.Ticket.Number==BuildInfo.Version);
        if(current==null)return 1;
        if(download)
        {
            var path=await new ReleaseFeed().Download(current,Root,new Progress<TransferStatus>(),default);
            Console.WriteLine("PASS downloaded and verified "+Path.GetFileName(path));
            File.Delete(path);
        }
        return 0;
    }
}
