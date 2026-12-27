using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media.Imaging;

namespace ServiceCenter;

public sealed partial class MainWindow
{
    static readonly Dictionary<int,BitmapSource> brandImages=new();
    internal static BitmapSource BrandImage(int size)
    {
        if(!brandImages.TryGetValue(size,out var image))
        {
            image=BitmapFrame.Create(new Uri($"pack://application:,,,/ServiceCenter;component/Assets/Brand/logo-{size}.png"),BitmapCreateOptions.PreservePixelFormat,BitmapCacheOption.OnLoad);
            image.Freeze();brandImages[size]=image;
        }
        return image;
    }
    UIElement WorkspaceBrand()
    {
        var row=new StackPanel{Orientation=Orientation.Horizontal,Margin=new Thickness(10,0,12,0)};
        row.Children.Add(new Image{Source=BrandImage(24),Width=24,Height=24,VerticalAlignment=VerticalAlignment.Center,Margin=new Thickness(0,0,6,0)});
        row.Children.Add(new TextBlock{Text=BuildInfo.Product,ToolTip=BuildInfo.WindowTitle(state.Language),FontSize=15,FontWeight=FontWeights.SemiBold,Foreground=fg,VerticalAlignment=VerticalAlignment.Center});
        return row;
    }
    [DllImport("dwmapi.dll")]static extern int DwmSetWindowAttribute(IntPtr window,int attribute,ref int value,int size);
    void InstallDesignSystem()
    {
        Icon=BrandImage(32);RefreshCommandLabels();
        EnsureDesignResources(Application.Current);
        UiAppearance.Configure(this);
    }
    internal static void EnsureDesignResources(Application application)
    {
        var resources=application.Resources.MergedDictionaries;
        var uri=new Uri("/ServiceCenter;component/DesignSystem.xaml",UriKind.Relative);
        if(!resources.Any(r=>r.Source==uri))resources.Add(new ResourceDictionary{Source=uri});
    }
}
