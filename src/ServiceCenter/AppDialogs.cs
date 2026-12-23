using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace ServiceCenter;

public static class AppDialogs
{
    public static Window Create(Window? owner,string title,UIElement content,int width=700,int height=600)
    {
        var window=new Window{Title=title,Width=width,Height=height,MinWidth=Math.Min(430,width),MinHeight=Math.Min(300,height),Background=new SolidColorBrush(Color.FromRgb(15,20,29)),Foreground=new SolidColorBrush(Color.FromRgb(235,242,249)),FontFamily=new FontFamily("Segoe UI Variable, Segoe UI"),FontSize=owner?.FontSize??14,Content=content,WindowStartupLocation=owner==null?WindowStartupLocation.CenterScreen:WindowStartupLocation.CenterOwner};
        if(owner?.IsLoaded==true)window.Owner=owner;
        if(owner!=null)foreach(var key in new[]{"ScrollRailBrush","ScrollGripBrush","ScrollActiveBrush"})if(owner.Resources.Contains(key))window.Resources[key]=owner.Resources[key];
        window.Resources.MergedDictionaries.Add(new ResourceDictionary{Source=new Uri("/ServiceCenter;component/ScrollStyles.xaml",UriKind.Relative)});UiAppearance.Configure(window);return window;
    }
    static bool? ShowNoticeDialog(Window dialog)
    {
        bool closing=false,finished=false;
        dialog.Closing+=async(_,args)=>
        {
            if(finished||!UiMotion.Enabled||!dialog.IsVisible||dialog.Dispatcher.HasShutdownStarted)return;
            args.Cancel=true;
            if(closing)return;
            closing=true;
            bool accepted=dialog.DialogResult==true;
            dialog.IsEnabled=false;
            int ms=UiMotion.Duration;
            dialog.BeginAnimation(Window.OpacityProperty,new System.Windows.Media.Animation.DoubleAnimation(1,0,TimeSpan.FromMilliseconds(ms)));
            await Task.Delay(ms);
            finished=true;
            if(!dialog.IsVisible)return;
            if(accepted)dialog.DialogResult=true;
            else dialog.Close();
        };
        return dialog.ShowDialog();
    }

    public static bool Confirm(Window owner,string title,string message,Action confirmed,bool ukrainian=false,NoticeLevel level=NoticeLevel.Warning)
    {
        var panel=new StackPanel{Margin=new Thickness(20)};var header=new DockPanel();var icon=NoticeVisuals.Symbol(level,30);DockPanel.SetDock(icon,Dock.Left);header.Children.Add(icon);header.Children.Add(NoticeVisuals.Body(new(level,title,message),ukrainian));panel.Children.Add(header);
        var buttons=new WrapPanel{HorizontalAlignment=HorizontalAlignment.Right,Margin=new Thickness(0,18,0,0)};Window? dialog=null;
        var cancel=NoticeVisuals.ActionButton(ukrainian?"Скасувати":"Отмена",()=>dialog?.Close());cancel.IsCancel=true;
        var accept=NoticeVisuals.ActionButton(ukrainian?"Підтвердити":"Подтвердить",()=>{dialog!.DialogResult=true;},true);if(level==NoticeLevel.Critical){accept.Background=new SolidColorBrush(Color.FromRgb(110,40,57));accept.Foreground=System.Windows.Media.Brushes.White;accept.BorderBrush=new SolidColorBrush(NoticeVisuals.Color(level));}
        buttons.Children.Add(cancel);buttons.Children.Add(accept);panel.Children.Add(buttons);dialog=Create(owner,title,new ScrollViewer{Content=panel,VerticalScrollBarVisibility=ScrollBarVisibility.Auto,HorizontalScrollBarVisibility=ScrollBarVisibility.Disabled},540,330);dialog.Loaded+=(_,_)=>cancel.Focus();
        bool result=ShowNoticeDialog(dialog)==true;if(result)confirmed();return result;
    }
    public static void Error(Window? owner,string title,Exception error,bool ukrainian=false,NoticeLevel level=NoticeLevel.Error)
        =>Message(owner,title,error.Message,ukrainian,level,error.ToString());
    public static void Message(Window? owner,string title,string message,bool ukrainian=false,NoticeLevel level=NoticeLevel.Info,string? details=null)
    {
        var panel=new StackPanel{Margin=new Thickness(20)};var row=new DockPanel();var icon=NoticeVisuals.Symbol(level,30);DockPanel.SetDock(icon,Dock.Left);row.Children.Add(icon);row.Children.Add(NoticeVisuals.Body(new(level,title,message,details),ukrainian));panel.Children.Add(row);
        Window? dialog=null;var close=NoticeVisuals.ActionButton(ukrainian?"Закрити":"Закрыть",()=>dialog?.Close(),true);close.IsCancel=true;close.IsDefault=true;close.HorizontalAlignment=HorizontalAlignment.Right;close.Margin=new Thickness(3,18,3,3);panel.Children.Add(close);
        dialog=Create(owner,title,new ScrollViewer{Content=panel,VerticalScrollBarVisibility=ScrollBarVisibility.Auto,HorizontalScrollBarVisibility=ScrollBarVisibility.Disabled},620,380);ShowNoticeDialog(dialog);
    }
}
