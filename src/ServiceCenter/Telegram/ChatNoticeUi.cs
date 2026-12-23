// SPDX-License-Identifier: GPL-3.0-only
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using ServiceCenter.Telegram.Unigram;

namespace ServiceCenter;

public sealed partial class MainWindow
{
    sealed record NoticeCard(ChatNotice Data,Window Popup,long Until);
    readonly List<NoticeCard> chatCards=new();
    readonly DispatcherTimer chatCardTimer=new(){Interval=TimeSpan.FromMilliseconds(100)};
    const int CardWidth=280,CardHeight=70,CardGap=8;
    void InitChatNotices()
    {
        chatCardTimer.Tick+=(_,_)=>ArrangeChatNotices();
        Closing+=(_,_)=>ClearChatNotices();
    }
    void RemoveChatCard(NoticeCard card)
    {
        chatCards.Remove(card);card.Popup.Close();
    }
    void ClearChatNotices()
    {
        chatCardTimer.Stop();
        foreach(var card in chatCards.ToArray())RemoveChatCard(card);
    }
    void ArrangeChatNotices()
    {
        var area=SystemParameters.WorkArea; // Primary monitor only. Output targets are always secondary.
        if(!state.TelegramNotifications||telegramClosing||area.Width<CardWidth+32||
            (state.OutputDevice!=""&&OutputDisplays().Any(d=>d.Primary&&d.Device==state.OutputDevice)))
        {ClearChatNotices();return;}
        double y=area.Bottom-16;
        foreach(var card in chatCards.ToArray().Reverse())
        {
            if(Environment.TickCount64>=card.Until||y-CardHeight<area.Top+8){RemoveChatCard(card);continue;}
            long remaining=card.Until-Environment.TickCount64;
            if(UiMotion.Enabled&&remaining>0&&remaining<=UiMotion.Duration&&!card.Popup.HasAnimatedProperties)
                card.Popup.BeginAnimation(OpacityProperty,new System.Windows.Media.Animation.DoubleAnimation(1,0,TimeSpan.FromMilliseconds(remaining)));
            card.Popup.Left=area.Right-CardWidth-16;
            card.Popup.Top=y-=CardHeight;
            y-=CardGap;
        }
        if(chatCards.Count==0)chatCardTimer.Stop();
    }
    ImageBrush? NoticePhoto(string? file)
    {
        try
        {
            if(string.IsNullOrEmpty(file)||!Path.IsPathFullyQualified(file))return null;
            var path=Path.GetFullPath(file);
            var local=Path.GetFullPath(Path.Combine(store.DirectoryPath,"Unigram"))+Path.DirectorySeparatorChar;
            if(!path.StartsWith(local,StringComparison.OrdinalIgnoreCase)||!File.Exists(path))return null;
            using var stream=File.OpenRead(path);
            if(stream.Length>2_000_000)return null;
            var bitmap=new BitmapImage();bitmap.BeginInit();bitmap.StreamSource=stream;bitmap.DecodePixelWidth=96;
            bitmap.CacheOption=BitmapCacheOption.OnLoad;bitmap.EndInit();bitmap.Freeze();
            return new ImageBrush(bitmap){Stretch=Stretch.UniformToFill};
        }
        catch(Exception){return null;} // A cache eviction must not prevent a message from showing.
    }
    void ReceiveChatNotice(ChatNotice notice)
    {
        var prior=chatCards.FirstOrDefault(c=>c.Data.Account==notice.Account&&c.Data.Id==notice.Id);
        if(notice.Removed){if(prior!=null)RemoveChatCard(prior);ArrangeChatNotices();return;}
        if(prior!=null||!state.TelegramNotifications||telegramClosing||ServiceRunning)return;
        var popup=new Window
        {
            Title="Telegram",WindowStyle=WindowStyle.None,ResizeMode=ResizeMode.NoResize,
            WindowStartupLocation=WindowStartupLocation.Manual,ShowActivated=false,ShowInTaskbar=false,
            AllowsTransparency=true,Background=Brushes.Transparent,Topmost=true,Width=CardWidth,Height=CardHeight,
            Cursor=System.Windows.Input.Cursors.Hand,FontFamily=new FontFamily("Segoe UI"),FontSize=14
        };
        var dock=new DockPanel{LastChildFill=true};
        string title=string.IsNullOrWhiteSpace(notice.Title)?"Telegram":notice.Title;
        var photo=NoticePhoto(notice.Photo);
        var avatar=new Border{Width=34,Height=34,CornerRadius=new CornerRadius(17),Background=photo??accent,Margin=new Thickness(0,0,9,0)};
        if(photo==null)avatar.Child=new TextBlock{Text=System.Globalization.StringInfo.GetNextTextElement(title.Trim()),Foreground=surface,FontSize=16,FontWeight=FontWeights.Bold,HorizontalAlignment=HorizontalAlignment.Center,VerticalAlignment=VerticalAlignment.Center};
        DockPanel.SetDock(avatar,Dock.Left);dock.Children.Add(avatar);
        var dismiss=new TextBlock{Text="×",FontSize=16,Foreground=muted,Padding=new Thickness(6,0,2,6),VerticalAlignment=VerticalAlignment.Top,ToolTip=T("Закрыть","Закрити")};
        DockPanel.SetDock(dismiss,Dock.Right);dock.Children.Add(dismiss);
        var lines=new StackPanel{VerticalAlignment=VerticalAlignment.Center};
        lines.Children.Add(new TextBlock{Text=title.ReplaceLineEndings(" "),FontSize=13,FontWeight=FontWeights.SemiBold,Foreground=fg,TextTrimming=TextTrimming.CharacterEllipsis});
        lines.Children.Add(new TextBlock{Text=notice.Body.ReplaceLineEndings(" "),TextWrapping=TextWrapping.Wrap,TextTrimming=TextTrimming.CharacterEllipsis,Foreground=muted,FontSize=12,LineHeight=16,LineStackingStrategy=LineStackingStrategy.BlockLineHeight,MaxHeight=32,Margin=new Thickness(0,2,0,0)});
        dock.Children.Add(lines);
        popup.Content=new Border{Background=surface,BorderBrush=accent,BorderThickness=new Thickness(1),CornerRadius=new CornerRadius(10),Padding=new Thickness(10,7,8,7),Child=dock};
        var card=new NoticeCard(notice,popup,Environment.TickCount64+5000);
        void ClearOne(){if(chatCards.Contains(card))RemoveChatCard(card);ArrangeChatNotices();}
        dismiss.MouseLeftButtonUp+=(_,e)=>{e.Handled=true;ClearOne();};
        popup.MouseLeftButtonUp+=async(_,_)=>{ClearOne();await OpenChatFromCard(notice);};
        popup.Closed+=(_,_)=>chatCards.Remove(card);
        if(chatCards.Count>=3)RemoveChatCard(chatCards[0]);
        chatCards.Add(card);ArrangeChatNotices();
        if(!chatCards.Contains(card))return;
        popup.Show();EnterView((UIElement)popup.Content,16,0);chatCardTimer.Start();
    }
    async Task OpenChatFromCard(ChatNotice notice)
    {
        try
        {
            if(telegramClosing||unigramProcess?.Commands is not {} commands)return;
            if(!Layout.TelegramVisible)ToggleWorkspacePanel("telegram");
            if(assistantOpen)OpenAssistant(false);
            if(WindowState==WindowState.Minimized)SystemCommands.RestoreWindow(this);
            Activate();UpdateLayout();
            await commands.Send("openNoticeChat",new OpenNoticeChat(notice.Account,notice.ChatId),telegramLifetime.Token);
        }
        catch(Exception error){TelegramError(error);}
    }
}
