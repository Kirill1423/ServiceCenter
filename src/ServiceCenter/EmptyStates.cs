using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace ServiceCenter;

public sealed partial class MainWindow
{
    UIElement EmptyState(string icon,string title,string message,string? actionLabel=null,Action? action=null,bool compact=false,bool inline=false)
    {
        if(inline)
        {
            var row=new Grid{Margin=new Thickness(12,6,12,6),VerticalAlignment=VerticalAlignment.Center,MaxWidth=900,Tag="EmptyState"};
            row.ColumnDefinitions.Add(new(){Width=GridLength.Auto});row.ColumnDefinitions.Add(new(){Width=new GridLength(1,GridUnitType.Star)});row.ColumnDefinitions.Add(new(){Width=GridLength.Auto});
            row.Children.Add(new ContentControl{Content=DesignIcon(icon,24),Foreground=accent,VerticalAlignment=VerticalAlignment.Center,Margin=new Thickness(0,0,12,0)});
            var text=new StackPanel{VerticalAlignment=VerticalAlignment.Center};text.Children.Add(new TextBlock{Text=title,FontWeight=FontWeights.SemiBold,TextWrapping=TextWrapping.Wrap});text.Children.Add(new TextBlock{Text=message,Foreground=muted,TextWrapping=TextWrapping.Wrap,Margin=new Thickness(0,4,0,0)});Grid.SetColumn(text,1);row.Children.Add(text);
            if(action!=null&&actionLabel!=null){var button=Button(actionLabel,action);button.Style=(Style)FindResource("AccentButton");button.VerticalAlignment=VerticalAlignment.Center;button.Margin=new Thickness(12,3,3,3);Grid.SetColumn(button,2);row.Children.Add(button);}return row;
        }
        var panel=new StackPanel{Margin=new Thickness(compact?6:18),MaxWidth=480,VerticalAlignment=VerticalAlignment.Center,Tag="EmptyState"};
        panel.Children.Add(new ContentControl{Content=DesignIcon(icon,compact?22:40),Foreground=accent,HorizontalAlignment=HorizontalAlignment.Center,Margin=new Thickness(0,0,0,compact?5:10)});
        panel.Children.Add(new TextBlock{Text=title,FontWeight=FontWeights.SemiBold,TextWrapping=TextWrapping.Wrap,TextAlignment=TextAlignment.Center});
        panel.Children.Add(new TextBlock{Text=message,TextWrapping=TextWrapping.Wrap,Foreground=muted,TextAlignment=TextAlignment.Center,Margin=new Thickness(0,compact?5:7,0,compact?5:10)});
        if(action!=null&&actionLabel!=null){var button=Button(actionLabel,action);button.Style=(Style)FindResource("AccentButton");button.HorizontalAlignment=HorizontalAlignment.Center;panel.Children.Add(button);}return panel;
    }
    UIElement Skeleton(int lines=3)
    {
        var panel=new StackPanel{Margin=new Thickness(14),Tag="Skeleton"};
        for(int i=0;i<lines;i++)
        {
            var line=new StackPanel{Margin=new Thickness(0,5,0,8)};line.Children.Add(new Border{Height=13,CornerRadius=new CornerRadius(5),Background=new SolidColorBrush(Color.FromRgb(44,63,78)),HorizontalAlignment=HorizontalAlignment.Left,Width=190+i%2*55,MaxWidth=300});
            line.Children.Add(new Border{Height=8,CornerRadius=new CornerRadius(4),Background=new SolidColorBrush(Color.FromRgb(34,48,64)),Margin=new Thickness(0,7,55,0)});panel.Children.Add(line);
        }
        System.Windows.Automation.AutomationProperties.SetName(panel,T("Загрузка","Завантаження"));return panel;
    }
    void FocusSongSearch(){songSearch.Focus();songSearch.SelectAll();}
    void OpenFolderSettings(){Settings();SelectSettingsCategory("folders");}
}
