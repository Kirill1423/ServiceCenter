using System.Diagnostics;
using System.IO;
using System.IO.Pipes;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;

namespace ServiceCenter;
public sealed record DisplayInfo(string Device,int X,int Y,int Width,int Height,bool Primary)
{
    public override string ToString()=>Device+" · "+Width+"×"+Height+(Primary?" · основной / основний":"");
    [StructLayout(LayoutKind.Sequential)]struct Rect{public int Left,Top,Right,Bottom;}
    [StructLayout(LayoutKind.Sequential,CharSet=CharSet.Unicode)]struct MonitorInfo{public int Size;public Rect Monitor,Work;public uint Flags;[MarshalAs(UnmanagedType.ByValTStr,SizeConst=32)]public string Device;}
    delegate bool Callback(IntPtr monitor,IntPtr dc,IntPtr rectangle,IntPtr data);
    [DllImport("user32.dll")]static extern bool EnumDisplayMonitors(IntPtr dc,IntPtr clip,Callback callback,IntPtr data);
    [DllImport("user32.dll",CharSet=CharSet.Unicode)]static extern bool GetMonitorInfo(IntPtr monitor,ref MonitorInfo info);
    public static List<DisplayInfo> All(){var list=new List<DisplayInfo>();EnumDisplayMonitors(IntPtr.Zero,IntPtr.Zero,(IntPtr monitor,IntPtr dc,IntPtr rect,IntPtr data)=>{var info=new MonitorInfo{Size=Marshal.SizeOf<MonitorInfo>(),Device=""};if(GetMonitorInfo(monitor,ref info))list.Add(new(info.Device,info.Monitor.Left,info.Monitor.Top,info.Monitor.Right-info.Monitor.Left,info.Monitor.Bottom-info.Monitor.Top,(info.Flags&1)!=0));return true;},IntPtr.Zero);return list;}
}
public sealed record OutputMessage(string Kind,long Sequence,string Color="#233339",string? Background=null,string? Frame=null,DisplayInfo? Display=null,int Slide=0,int Total=0,int FadeMs=0);
public sealed class OutputWindow:Window
{
    readonly string pipeName;readonly bool testSurface;readonly Grid surface=new();readonly Image frame=new(){Stretch=Stretch.Uniform};readonly Image background=new(){Stretch=Stretch.UniformToFill};readonly DispatcherTimer watchdog=new(){Interval=TimeSpan.FromMilliseconds(300)};long heartbeat=Environment.TickCount64;bool closing;long sequence=-1;string? displayDevice;
    public bool IsShowingFrame=>frame.Source!=null;
    public string? LastFrame {get;private set;}
    bool listening;
    static readonly IntPtr HwndTop=IntPtr.Zero;
    const uint NoActivate=0x0010;
    delegate bool WindowCallback(IntPtr window,IntPtr data);
    [DllImport("user32.dll")]static extern bool EnumWindows(WindowCallback callback,IntPtr data);
    [DllImport("user32.dll")]static extern bool IsWindowVisible(IntPtr window);
    [DllImport("user32.dll")]static extern bool IsIconic(IntPtr window);
    [DllImport("user32.dll",CharSet=CharSet.Unicode)]static extern int GetClassName(IntPtr window,StringBuilder name,int count);
    [DllImport("user32.dll",EntryPoint="GetWindowLongW")]static extern int GetWindowLong(IntPtr window,int index);
    [DllImport("user32.dll")]static extern bool SetWindowPos(IntPtr window,IntPtr after,int x,int y,int width,int height,uint flags);
    public OutputWindow(string pipe,bool testSurface=false){pipeName=pipe;this.testSurface=testSurface;Title="ServiceCenter Output";WindowStyle=testSurface?WindowStyle.SingleBorderWindow:WindowStyle.None;ResizeMode=ResizeMode.NoResize;ShowInTaskbar=testSurface;ShowActivated=false;Background=new SolidColorBrush(Color.FromRgb(35,51,57));Content=surface;surface.Children.Add(background);surface.Children.Add(frame);Width=testSurface?400:1;Height=testSurface?250:1;Left=testSurface?100:-30000;Top=testSurface?100:-30000;
        Closing+=(s,e)=>{if(!closing)e.Cancel=true;};watchdog.Tick+=(s,e)=>{if(Environment.TickCount64-heartbeat>=OutputController.HoldMilliseconds){frame.Source=null;LastFrame=null;}if(!testSurface&&displayDevice!=null&&!DisplayInfo.All().Any(d=>d.Device==displayDevice&&!d.Primary)){frame.Source=null;Hide();}};watchdog.Start();Loaded+=(s,e)=>{if(listening)return;listening=true;if(!testSurface)Hide();_=Listen();};
    }
    async Task Listen(){while(!closing){try{using var server=new NamedPipeServerStream(pipeName,PipeDirection.In,1,PipeTransmissionMode.Byte,PipeOptions.Asynchronous|PipeOptions.CurrentUserOnly);await server.WaitForConnectionAsync();sequence=-1;using var reader=new StreamReader(server);string? line;while((line=await reader.ReadLineAsync())!=null){if(line.Length>50_000_000)break;var message=JsonSerializer.Deserialize<OutputMessage>(line);if(message!=null){heartbeat=Environment.TickCount64;Apply(message);}}}catch(Exception e)when(e is IOException or JsonException){}}}
    void UpdateFrame(OutputMessage message)
    {
        var next=message.Kind=="live"?Decode(message.Frame):null;
        bool wasVisible=LastFrame!=null;
        LastFrame=next==null?null:message.Frame;
        frame.BeginAnimation(OpacityProperty,null);
        if(next!=null||!wasVisible)frame.Source=next;
        if(!UiMotion.Allowed||message.FadeMs<=0||wasVisible==(next!=null)){frame.Source=next;return;}
        var fade=new System.Windows.Media.Animation.DoubleAnimation(wasVisible?1:0,wasVisible?0:1,
            TimeSpan.FromMilliseconds(Math.Min(message.FadeMs,500)));
        if(next==null)fade.Completed+=(_,_)=>{if(LastFrame==null)frame.Source=null;};
        frame.BeginAnimation(OpacityProperty,fade);
    }
    void Apply(OutputMessage message){if(message.Kind=="heartbeat")return;if(message.Sequence<sequence)return;sequence=message.Sequence;if(message.Kind=="close"){closing=true;watchdog.Stop();Close();return;}try{Background=(Brush)new BrushConverter().ConvertFromString(message.Color)!;}catch{Background=Brushes.SlateGray;}
        background.Source=Decode(message.Background);if(!testSurface){if(message.Display is DisplayInfo requested){displayDevice=requested.Device;var monitor=DisplayInfo.All().FirstOrDefault(d=>d.Device==requested.Device&&!d.Primary);if(monitor==null){frame.Source=null;Hide();return;}PlaceBehindOtherWindows(monitor);}else{frame.Source=null;Hide();return;}}
        UpdateFrame(message);
    }
    void PlaceBehindOtherWindows(DisplayInfo monitor)=>PlaceSurface(this,monitor);
    [DllImport("user32.dll",CharSet=CharSet.Unicode)]static extern int GetWindowText(IntPtr window,StringBuilder title,int count);
    internal static void PlaceSurface(Window target,DisplayInfo monitor,bool video=false)
    {
        if(!target.IsVisible)target.Show();
        var handle=new WindowInteropHelper(target).Handle;
        var after=HwndTop;
        // Stop above the desktop. HWND_BOTTOM can put the projector behind
        // Explorer's wallpaper and icons, making a running output invisible.
        EnumWindows((window,_)=>
        {
            if(window==handle||!IsWindowVisible(window)||IsIconic(window))return true;
            var name=new StringBuilder(256);GetClassName(window,name,name.Capacity);
            if(name.ToString() is "Progman" or "WorkerW")return false;
            if(video && GetWindowText(window,name,name.Capacity)>0 && name.ToString()=="ServiceCenter Output")return false;
            if((GetWindowLong(window,-20)&8)==0)after=window;
            return true;
        },IntPtr.Zero);
        if(!SetWindowPos(handle,after,monitor.X,monitor.Y,monitor.Width,monitor.Height,NoActivate))
            SetWindowPos(handle,HwndTop,monitor.X,monitor.Y,monitor.Width,monitor.Height,NoActivate);
    }
    static BitmapSource? Decode(string? data){if(data==null)return null;try{using var memory=new MemoryStream(Convert.FromBase64String(data));var image=new BitmapImage();image.BeginInit();image.CacheOption=BitmapCacheOption.OnLoad;image.StreamSource=memory;image.EndInit();image.Freeze();return image;}catch{return null;}}
}
public static class SlideBitmap
{
    public static byte[] Encode(Canvas canvas,int maxWidth=1920){if(canvas is CachedSlide page&&page.Width==maxWidth)return page.Png();var png=new PngBitmapEncoder();png.Frames.Add(BitmapFrame.Create(Source(canvas,maxWidth)));using var output=new MemoryStream();png.Save(output);return output.ToArray();}
    public static BitmapSource Source(Canvas canvas,int width=240)
    {
        if(!double.IsFinite(canvas.Width)||!double.IsFinite(canvas.Height)||canvas.Width<=0||canvas.Height<=0)throw new InvalidDataException("Invalid slide dimensions");
        if(canvas is CachedSlide page)return page.Decode(Math.Clamp(width,1,8192));
        canvas.Measure(new Size(canvas.Width,canvas.Height));canvas.Arrange(new Rect(0,0,canvas.Width,canvas.Height));canvas.UpdateLayout();
        double scale=Math.Min(Math.Clamp(width,1,8192)/canvas.Width,8192/canvas.Height);
        // Render vectors at the requested pixel size instead of enlarging a smaller PNG.
        var bitmap=new RenderTargetBitmap(Math.Max(1,(int)Math.Round(canvas.Width*scale)),Math.Max(1,(int)Math.Round(canvas.Height*scale)),96*scale,96*scale,PixelFormats.Pbgra32);
        bitmap.Render(canvas);bitmap.Freeze();return bitmap;
    }
}
