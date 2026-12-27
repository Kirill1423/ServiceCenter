using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Shapes;

namespace ServiceCenter;

public sealed class StartupSplash:Window
{
    readonly TranslateTransform movement=new();bool completing;
    readonly TextBlock subtitle=new(){FontSize=16,TextAlignment=TextAlignment.Center,Margin=new Thickness(0,4,0,0)};
    readonly TextBlock progress=new(){FontSize=13,Foreground=new SolidColorBrush(Color.FromRgb(155,174,194)),TextAlignment=TextAlignment.Center,Margin=new Thickness(0,8,0,22)};
    internal void SetLanguage(string language)
    {
        subtitle.Text=BuildInfo.Subtitle(language);
        progress.Text=language=="uk"?"Підготовка робочого простору…":"Подготовка рабочего пространства…";
    }
    public StartupSplash()
    {
        Title=BuildInfo.Product;Width=470;Height=320;ResizeMode=ResizeMode.NoResize;WindowStyle=WindowStyle.None;ShowInTaskbar=false;ShowActivated=false;WindowStartupLocation=WindowStartupLocation.CenterScreen;
        FontFamily=new FontFamily("Segoe UI Variable, Segoe UI");Foreground=new SolidColorBrush(Color.FromRgb(235,242,249));Background=new SolidColorBrush(Color.FromRgb(15,20,29));UiAppearance.Configure(this);
        var body=new StackPanel{Margin=new Thickness(36),VerticalAlignment=VerticalAlignment.Center};body.Children.Add(new Image{Source=MainWindow.BrandImage(128),Width=88,Height=88,HorizontalAlignment=HorizontalAlignment.Center,Margin=new Thickness(0,0,0,18)});
        body.Children.Add(new TextBlock{Text=BuildInfo.Product,FontSize=30,FontWeight=FontWeights.SemiBold,TextAlignment=TextAlignment.Center});
        SetLanguage("ru");body.Children.Add(subtitle);body.Children.Add(progress);
        var rail=new Grid{Height=3,ClipToBounds=true,Background=new SolidColorBrush(Color.FromRgb(35,52,65))};rail.Children.Add(new Rectangle{Width=80,Fill=new SolidColorBrush(Color.FromRgb(32,214,206)),HorizontalAlignment=HorizontalAlignment.Left,RenderTransform=movement});body.Children.Add(rail);
        Content=new Border{Child=body,CornerRadius=new CornerRadius(16),BorderThickness=new Thickness(1),BorderBrush=new SolidColorBrush(Color.FromRgb(49,82,96)),Background=new LinearGradientBrush(Color.FromArgb(200,26,45,61),Color.FromArgb(210,13,23,34),45)};
        Loaded+=(_,_)=>{UiMotion.FadeIn(this,160);if(UiMotion.Enabled)movement.BeginAnimation(TranslateTransform.XProperty,new DoubleAnimation(-80,400,TimeSpan.FromSeconds(1.3)){RepeatBehavior=RepeatBehavior.Forever});};
        Closed+=(_,_)=>{movement.BeginAnimation(TranslateTransform.XProperty,null);BeginAnimation(OpacityProperty,null);};
    }
    public void Complete()
    {
        if(completing)return;completing=true;movement.BeginAnimation(TranslateTransform.XProperty,null);
        if(!UiMotion.Enabled){Close();return;}
        var fade=new DoubleAnimation(1,0,TimeSpan.FromMilliseconds(130));fade.Completed+=(_,_)=>Close();BeginAnimation(OpacityProperty,fade);
    }
}
