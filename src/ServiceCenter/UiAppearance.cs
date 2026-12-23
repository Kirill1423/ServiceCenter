using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;

namespace ServiceCenter;

public static class UiMotion
{
    public static bool InterfaceOn=true;
    public static int Duration=200;
    public static bool Enabled=>InterfaceOn&&Allowed;
    public static bool Allowed=>SystemParameters.ClientAreaAnimation&&!SystemParameters.HighContrast&&!SystemParameters.IsRemoteSession;
    public static void FadeIn(UIElement element,int milliseconds=0)
    {
        element.BeginAnimation(UIElement.OpacityProperty,null);element.Opacity=1;
        if(Enabled)element.BeginAnimation(UIElement.OpacityProperty,new DoubleAnimation(.58,1,TimeSpan.FromMilliseconds(milliseconds==0?Duration:milliseconds)){EasingFunction=new CubicEase{EasingMode=EasingMode.EaseOut},FillBehavior=FillBehavior.Stop});
    }
    public static void ButtonFeedback(Button button)
    {
        button.MouseEnter+=(_,_)=>{if(button.IsEnabled)FadeIn(button,Duration/2);};
        button.PreviewMouseLeftButtonDown+=(_,_)=>{if(Enabled&&button.IsEnabled)button.BeginAnimation(UIElement.OpacityProperty,new DoubleAnimation(1,.84,TimeSpan.FromMilliseconds(65)){AutoReverse=true,FillBehavior=FillBehavior.Stop});};
        button.Unloaded+=(_,_)=>button.BeginAnimation(UIElement.OpacityProperty,null);
    }
}

public static class UiAppearance
{
    [StructLayout(LayoutKind.Sequential)]struct Margins{public int Left,Right,Top,Bottom;}
    [DllImport("dwmapi.dll")]static extern int DwmSetWindowAttribute(IntPtr window,int attribute,ref int value,int size);
    [DllImport("dwmapi.dll")]static extern int DwmExtendFrameIntoClientArea(IntPtr window,ref Margins margins);
    public static readonly DependencyProperty AcrylicActiveProperty=DependencyProperty.RegisterAttached("AcrylicActive",typeof(bool),typeof(UiAppearance),new PropertyMetadata(false));
    public static bool GetAcrylicActive(Window window)=>(bool)window.GetValue(AcrylicActiveProperty);
    public static bool MaterialsAllowed
    {
        get
        {
            if(!OperatingSystem.IsWindowsVersionAtLeast(10,0,22621)||SystemParameters.HighContrast||SystemParameters.IsRemoteSession||(RenderCapability.Tier>>16)==0)return false;
            try{return new Windows.UI.ViewManagement.UISettings().AdvancedEffectsEnabled;}catch{return false;}
        }
    }
    public static void Configure(Window window,bool acrylic=true)
    {
        window.Icon??=MainWindow.BrandImage(32);
        window.SourceInitialized+=(_,_)=>
        {
            if(!OperatingSystem.IsWindowsVersionAtLeast(10,0,22000))return;
            var handle=new WindowInteropHelper(window).Handle;int dark=1;DwmSetWindowAttribute(handle,20,ref dark,sizeof(int));
            if(!acrylic||!MaterialsAllowed||window.AllowsTransparency)return;
            int material=3;
            if(DwmSetWindowAttribute(handle,38,ref material,sizeof(int))!=0)return;
            var margins=new Margins{Left=-1,Right=-1,Top=-1,Bottom=-1};
            if(DwmExtendFrameIntoClientArea(handle,ref margins)!=0){int none=1;DwmSetWindowAttribute(handle,38,ref none,sizeof(int));return;}
            if(HwndSource.FromHwnd(handle)?.CompositionTarget is HwndTarget target)target.BackgroundColor=Colors.Transparent;
            window.Background=new SolidColorBrush(Color.FromArgb(238,15,20,29));window.SetValue(AcrylicActiveProperty,true);
        };
    }
}
