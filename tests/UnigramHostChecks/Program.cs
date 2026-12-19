using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Threading;
using System.Diagnostics;
using System.IO;
using System.Globalization;
using System.Reflection;
using ServiceCenter.Telegram.Unigram;

class Checks
{
    [DllImport("user32.dll")]static extern IntPtr GetParent(IntPtr window);
    [DllImport("user32.dll")]static extern bool GetClientRect(IntPtr window,out RectI rect);
    [DllImport("user32.dll")]static extern bool PostMessageW(IntPtr window,uint message,IntPtr wParam,IntPtr lParam);
    [StructLayout(LayoutKind.Sequential)]struct RectI{public int Left,Top,Right,Bottom;}
    static void Check(bool value,string text){if(!value)throw new Exception(text);Console.WriteLine("PASS "+text);}
    [STAThread]static void Main(string[] args)
    {
        if(args.SequenceEqual(new[]{"--child"}))
        {
            var childApp=new Application();var child=new Window{Title="Separate process dock probe",Width=350,Height=500,Left=-30000,Top=-30000,ShowActivated=false,Content=new TextBlock{Text="Separate process probe"}};
            child.Loaded+=(s,e)=>{Console.WriteLine(new WindowInteropHelper(child).Handle.ToInt64().ToString(CultureInfo.InvariantCulture));Console.Out.Flush();};childApp.Run(child);return;
        }
        var app=new Application{ShutdownMode=ShutdownMode.OnExplicitShutdown};SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext());var task=args.Length==2&&args[0].StartsWith("--unigram")?RunUnigram(args[1],args[0]!="--unigram-startup",args[0]=="--unigram-fixture"):Run();while(!task.IsCompleted){Dispatcher.CurrentDispatcher.Invoke(()=>{},DispatcherPriority.Background);Thread.Sleep(10);}task.GetAwaiter().GetResult();app.Shutdown();
    }
    static async Task RunUnigram(string executable,bool attach,bool fixture)
    {
        await using var process=new UnigramProcess();var content=new ContentControl{HorizontalContentAlignment=HorizontalAlignment.Stretch,VerticalContentAlignment=VerticalAlignment.Stretch};var grid=new Grid();grid.ColumnDefinitions.Add(new(){Width=new GridLength(1,GridUnitType.Star)});grid.ColumnDefinitions.Add(new(){Width=new GridLength(430)});
        grid.Children.Add(new TextBlock{Text="Development probe — isolated Unigram profile. This is not a release of ServiceCenter.",TextWrapping=TextWrapping.Wrap,Margin=new Thickness(15)});Grid.SetColumn(content,1);grid.Children.Add(content);var owner=new Window{Title="Unigram integration probe",Width=1100,Height=850,Content=grid};
        NativeDockHost? dock=null;using var timeout=new CancellationTokenSource(TimeSpan.FromSeconds(60));
        try
        {
            owner.Show();string data=Path.Combine(AppContext.BaseDirectory,"UnigramProbe-"+Guid.NewGuid().ToString("N"));
            if(fixture)
            {
                string mock=Path.Combine(data,"LocalState","mock");Directory.CreateDirectory(mock);
                File.Copy(Path.Combine(AppContext.BaseDirectory,"Fixtures","scenario.json"),Path.Combine(mock,"scenario.json"));
                using(var demo=System.IO.Compression.ZipFile.Open(Path.Combine(mock,"test.pptx"),System.IO.Compression.ZipArchiveMode.Create))
                using(var writer=new StreamWriter(demo.CreateEntry("ppt/presentation.xml").Open()))writer.Write("<presentation/>");
                process.Presentation+=item=>Console.WriteLine("TEST FILE "+item.Name+" POWERPOINT="+item.PowerPoint+" LOCAL="+File.Exists(item.LocalFile));
                Environment.SetEnvironmentVariable("SERVICECENTER_UNIGRAM_FIXTURE","1");
                new ServiceCenter.Telegram.TelegramSecrets(Path.Combine(Path.GetDirectoryName(data)!,"telegram")).Save(1,new string('0',32));
                Console.WriteLine("OFFLINE FIXTURE ONLY; NO REAL TELEGRAM ACCOUNT");
            }
            if(attach){dock=new NativeDockHost(IntPtr.Zero,0);content.Content=dock;owner.UpdateLayout();}
            var handle=await process.Start(Path.GetFullPath(executable),data,(message,token)=>{Console.WriteLine("RECEIVED SELECTED MESSAGE "+message.ChatId+"/"+message.MessageId);return Task.CompletedTask;},timeout.Token,dock?.Handle??IntPtr.Zero);
            if(!fixture){var response=await process.Commands!.Send("tdRequest",new Dictionary<string,object>{{"@type","getAuthorizationState"}},timeout.Token);Check(response.GetProperty("@type").GetString()!.StartsWith("authorizationState",StringComparison.Ordinal),"Actual release TDLib answers through Unigram's existing receive loop without an account");}
            if(!attach){Console.WriteLine("STARTUP ONLY HWND="+handle);await Task.Delay(10000);using var child=Process.GetProcessById(process.ProcessId);Check(!child.HasExited,"Unigram survives startup without reparenting");return;}
            dock!.AdoptAttachedWindow(handle,process.ProcessId);await Task.Delay(1000);Console.WriteLine($"DOCK client={handle} container={dock.Handle} parent={GetParent(handle)} size={dock.ActualWidth}x{dock.ActualHeight}");Check(dock.Handle!=IntPtr.Zero&&GetParent(handle)==dock.Handle,"Actual Unigram window is inside the right panel");
            grid.ColumnDefinitions[1].Width=new GridLength(520);await Task.Delay(1000);GetClientRect(handle,out var rect);Check(rect.Right>=500,"Actual Unigram follows panel resizing");
            if(fixture && Environment.GetEnvironmentVariable("SERVICECENTER_TEST_NOTICE_CHAT")=="1")
            {
                await Task.Delay(2500);
                try
                {
                    await process.Commands!.Send("openNoticeChat",new OpenNoticeChat(100,-1002000001),timeout.Token);
                    throw new Exception("Unexpected navigation across accounts");
                }
                catch(IOException error)when(error.Message.Contains("аккаунт")){Check(true,"Cross-account notice rejected");}
                var result=await process.Commands!.Send("openNoticeChat",new OpenNoticeChat(0,-1002000001),timeout.Token);
                Check(result.GetProperty("accepted").GetBoolean(),"Test notification requests the fixture chat without sending a message");
            }
            var closed=new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);owner.Closed+=(s,e)=>closed.TrySetResult();
            await Task.WhenAny(Task.Delay(TimeSpan.FromMinutes(fixture?5:1.5)),closed.Task);
        }
        finally{dock?.Dispose();owner.Close();}
    }
    static async Task Run()
    {
        // This is a WPF probe, not Unigram. Real WinUI input/popups remain to be verified.
        var client=new Window{Title="Dock probe (not Unigram)",Width=350,Height=500,ShowActivated=false,Content=new TextBlock{Text="Dock probe"}};client.Show();await Task.Delay(100);var handle=new WindowInteropHelper(client).Handle;
        var host=new NativeDockHost(handle,Environment.ProcessId);var panel=new Grid();panel.ColumnDefinitions.Add(new(){Width=new GridLength(1,GridUnitType.Star)});panel.ColumnDefinitions.Add(new(){Width=new GridLength(320)});Grid.SetColumn(host,1);panel.Children.Add(host);
        var owner=new Window{Title="ServiceCenter dock test",Width=900,Height=650,Content=panel,ShowActivated=false};
        try
        {
            owner.Show();await Task.Delay(200);Check(GetParent(handle)==host.Handle,"Client is embedded as a child in right column");GetClientRect(handle,out var first);Check(first.Right>=300&&first.Bottom>500,"Embedded window receives panel size");
            panel.ColumnDefinitions[1].Width=new GridLength(430);await Task.Delay(150);GetClientRect(handle,out var resized);Check(resized.Right>first.Right,"Native client follows column resizing");
            host.Dispose();Check(GetParent(handle)==IntPtr.Zero,"Disposal detaches native window before removing container");
        }
        finally{owner.Close();client.Close();}
        var start=new ProcessStartInfo(Environment.ProcessPath!){UseShellExecute=false,RedirectStandardOutput=true,CreateNoWindow=true};
        if(string.Equals(Path.GetFileNameWithoutExtension(Environment.ProcessPath),"dotnet",StringComparison.OrdinalIgnoreCase))start.ArgumentList.Add(Assembly.GetEntryAssembly()!.Location);
        start.ArgumentList.Add("--child");using var process=Process.Start(start)!;IntPtr external=IntPtr.Zero;Window? container=null;NativeDockHost? externalHost=null;
        try
        {
            string? line=await process.StandardOutput.ReadLineAsync().WaitAsync(TimeSpan.FromSeconds(10));external=new IntPtr(long.Parse(line!,CultureInfo.InvariantCulture));
            externalHost=new NativeDockHost(external,process.Id);container=new Window{Title="Cross-process probe",Width=600,Height=500,Content=externalHost,ShowActivated=false};container.Show();await Task.Delay(200);
            Check(GetParent(external)==externalHost.Handle,"Separate-process window embeds into WPF host");container.Width=750;await Task.Delay(150);GetClientRect(external,out var rect);Check(rect.Right>650,"Separate-process child follows resize");
            externalHost.Dispose();Check(GetParent(external)==IntPtr.Zero,"Separate-process child detaches cleanly");
        }
        finally
        {
            externalHost?.Dispose();container?.Close();if(external!=IntPtr.Zero)PostMessageW(external,0x0010,IntPtr.Zero,IntPtr.Zero);
            using var timeout=new CancellationTokenSource(TimeSpan.FromSeconds(5));try{await process.WaitForExitAsync(timeout.Token);}catch(OperationCanceledException){process.Kill(true);await process.WaitForExitAsync();}
        }
        Console.WriteLine("NATIVE DOCK PROBE PASSED; REAL UNIGRAM NOT YET TESTED");
    }
}
