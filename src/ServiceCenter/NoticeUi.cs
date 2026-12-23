using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Threading;

namespace ServiceCenter;

public enum NoticeLevel{Info,Success,Warning,Error,Critical}
public sealed record AppNotice(NoticeLevel Level,string Title,string Message,string? Details=null,string? ActionLabel=null,Action? Action=null);

public static class NoticeVisuals
{
    public static Color Color(NoticeLevel level)=>level switch{NoticeLevel.Success=>Colors.Turquoise,NoticeLevel.Warning=>System.Windows.Media.Color.FromRgb(231,185,91),NoticeLevel.Error=>System.Windows.Media.Color.FromRgb(240,135,145),NoticeLevel.Critical=>System.Windows.Media.Color.FromRgb(255,107,123),_=>System.Windows.Media.Color.FromRgb(116,194,240)};
    public static string Icon(NoticeLevel level)=>level switch{NoticeLevel.Success=>"lucide-circle-check",NoticeLevel.Warning=>"lucide-triangle-alert",NoticeLevel.Error or NoticeLevel.Critical=>"lucide-circle-alert",_=>"lucide-info"};
    public static ContentControl Symbol(NoticeLevel level,int size=24)=>new(){Content=MainWindow.CreateDesignIcon(Icon(level),size),Foreground=new SolidColorBrush(Color(level)),VerticalAlignment=VerticalAlignment.Top,Margin=new Thickness(0,0,12,0)};
    public static Button ActionButton(string text,Action action,bool accent=false)
    {
        var button=new Button{Content=text,Margin=new Thickness(3),Padding=new Thickness(10,6,10,6)};if(accent)button.SetResourceReference(FrameworkElement.StyleProperty,"AccentButton");button.Click+=(_,_)=>action();UiMotion.ButtonFeedback(button);return button;
    }
    public static FrameworkElement Body(AppNotice notice,bool ukrainian=false)
    {
        var body=new StackPanel();body.Children.Add(new TextBlock{Text=notice.Title,FontWeight=FontWeights.SemiBold,TextWrapping=TextWrapping.Wrap});
        if(!string.IsNullOrWhiteSpace(notice.Message))body.Children.Add(new TextBlock{Text=notice.Message,TextWrapping=TextWrapping.Wrap,TextTrimming=TextTrimming.CharacterEllipsis,MaxHeight=110,ToolTip=notice.Message,Margin=new Thickness(0,5,0,0)});
        if(!string.IsNullOrWhiteSpace(notice.Details))
        {
            var details=new TextBox{Text=notice.Details,IsReadOnly=true,TextWrapping=TextWrapping.Wrap,MaxHeight=150,VerticalScrollBarVisibility=ScrollBarVisibility.Auto,Margin=new Thickness(0,8,0,0),FontSize=12};AutomationProperties.SetName(details,ukrainian?"Подробиці помилки":"Подробности ошибки");
            body.Children.Add(new Expander{Header=ukrainian?"Подробиці":"Подробности",Content=details,Margin=new Thickness(0,6,0,0)});
        }
        return body;
    }
}

public sealed class NoticePresenter:ContentControl,IDisposable
{
    readonly DispatcherTimer timeout=new(){Interval=TimeSpan.FromSeconds(7)};
    int generation;
    public AppNotice? Current {get;private set;}
    public NoticePresenter(){Visibility=Visibility.Collapsed;Tag="NoticeHost";HorizontalContentAlignment=HorizontalAlignment.Stretch;timeout.Tick+=(_,_)=>Dismiss();Unloaded+=(_,_)=>timeout.Stop();Loaded+=(_,_)=>{if(Current?.Level is NoticeLevel.Info or NoticeLevel.Success)timeout.Start();};}
    public void Show(AppNotice notice,bool ukrainian=false)
    {
        timeout.Stop();generation++;Current=notice;BeginAnimation(OpacityProperty,null);Opacity=1;
        var grid=new Grid();grid.ColumnDefinitions.Add(new(){Width=GridLength.Auto});grid.ColumnDefinitions.Add(new(){Width=new GridLength(1,GridUnitType.Star)});grid.ColumnDefinitions.Add(new(){Width=GridLength.Auto});
        grid.Children.Add(NoticeVisuals.Symbol(notice.Level));var body=new ScrollViewer{Content=NoticeVisuals.Body(notice,ukrainian),MaxHeight=180,VerticalScrollBarVisibility=ScrollBarVisibility.Auto,HorizontalScrollBarVisibility=ScrollBarVisibility.Disabled};Grid.SetColumn(body,1);grid.Children.Add(body);
        var actions=new StackPanel{Orientation=Orientation.Horizontal,VerticalAlignment=VerticalAlignment.Center,Margin=new Thickness(8,0,0,0)};
        if(notice.Action!=null&&notice.ActionLabel!=null)actions.Children.Add(NoticeVisuals.ActionButton(notice.ActionLabel,notice.Action));
        var close=NoticeVisuals.ActionButton("",Dismiss);close.Padding=new Thickness(0);close.MinWidth=close.MinHeight=close.Height=close.Width=30;
        close.HorizontalContentAlignment=HorizontalAlignment.Center;close.VerticalContentAlignment=VerticalAlignment.Center;
        close.Content=MainWindow.CreateDesignIcon("lucide-x",16);close.ToolTip=ukrainian?"Закрити сповіщення":"Закрыть уведомление";AutomationProperties.SetName(close,(string)close.ToolTip);actions.Children.Add(close);Grid.SetColumn(actions,2);grid.Children.Add(actions);
        var color=NoticeVisuals.Color(notice.Level);var tint=System.Windows.Media.Color.FromArgb(30,color.R,color.G,color.B);
        var card=new Border{Child=grid,CornerRadius=new CornerRadius(8),BorderThickness=new Thickness(2,1,1,1),BorderBrush=new SolidColorBrush(color),Padding=new Thickness(12),Margin=new Thickness(3,7,3,3),Background=new LinearGradientBrush(tint,System.Windows.Media.Color.FromArgb(245,24,32,44),0)};
        Content=card;Visibility=Visibility.Visible;UiMotion.FadeIn(this);
        if(notice.Level is NoticeLevel.Info or NoticeLevel.Success)timeout.Start();
    }
    public async void Dismiss()
    {
        timeout.Stop();int request=++generation;
        if(UiMotion.Enabled&&Visibility==Visibility.Visible){BeginAnimation(OpacityProperty,new DoubleAnimation(1,0,TimeSpan.FromMilliseconds(UiMotion.Duration)));await Task.Delay(UiMotion.Duration);}
        if(request!=generation)return;BeginAnimation(OpacityProperty,null);Opacity=1;Visibility=Visibility.Collapsed;Content=null;Current=null;
    }
    public void Dispose(){timeout.Stop();generation++;BeginAnimation(OpacityProperty,null);Content=null;Current=null;Visibility=Visibility.Collapsed;}
}

public sealed partial class MainWindow
{
    readonly NoticePresenter noticeHost=new();
    void ShowNotice(NoticeLevel level,string title,string message="",Exception? error=null,string? actionLabel=null,Action? action=null)
    {status.Text=message.Length>0?message:title;if(ServiceRunning&&action==null&&level is NoticeLevel.Info or NoticeLevel.Success)return;noticeHost.Show(new(level,title,message,error?.ToString(),actionLabel,action),state.Language=="uk");}
    void ReportError(string title,Exception error,string? actionLabel=null,Action? action=null)=>ShowNotice(NoticeLevel.Error,title,error.Message,error,actionLabel,action);
    void OpenOutputSettings(){Settings();SelectSettingsCategory("output");}
}
