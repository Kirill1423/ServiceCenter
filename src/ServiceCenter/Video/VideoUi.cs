// SPDX-License-Identifier: GPL-3.0-only
using System.ComponentModel;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using Microsoft.Win32;
using ServiceCenter.Telegram.Unigram;

namespace ServiceCenter;

public sealed partial class MainWindow
{
    StackPanel? videoRoot;
    VideoSession? video;
    ListBox videoList=null!;
    Border videoSlot=null!;
    TextBlock videoTitle=null!,videoBadge=null!,videoTime=null!,videoCount=null!;
    Button videoPlay=null!,videoStop=null!,videoSend=null!,videoHide=null!,videoSound=null!;
    Slider videoSeek=null!;
    TextBox videoLink=null!;
    bool refreshingVideo,seekingVideo,videoMuted;

    void InitVideo()
    {
        VideoFiles.Normalize(state);
        var property=DependencyPropertyDescriptor.FromProperty(ContentControl.ContentProperty,typeof(ContentControl));
        void Changed(object? sender,EventArgs args){if(videoRoot!=null&&center.Content!=videoRoot)CloseVideoPane();}
        property.AddValueChanged(center,Changed);
        outputTimer.Tick+=(_,_)=>CheckVideoScreen();
        workScroll.SizeChanged+=(_,_)=>ResizeVideo();
        Closed+=(_,_)=>{property.RemoveValueChanged(center,Changed);CloseVideoPane();};
    }
    void CloseVideoPane()
    {
        if(videoRoot==null)return;
        ReleaseVideo();videoRoot=null;
    }
    void OpenVideoPane()
    {
        if(videoRoot!=null||closingWindow)return;
        presenterOpenCancel?.Cancel();
        testPreviewActive=false;
        HighlightWorkspaceTab("video");
        videoTitle=Text("");videoTitle.FontWeight=FontWeights.SemiBold;
        videoTitle.TextWrapping=TextWrapping.NoWrap;videoTitle.TextTrimming=TextTrimming.CharacterEllipsis;
        videoBadge=Text("",true);
        var header=new DockPanel();
        DockPanel.SetDock(videoBadge,Dock.Right);header.Children.Add(videoBadge);header.Children.Add(videoTitle);
        videoSlot=new Border{Background=Brushes.Black,Height=240,ClipToBounds=true,Margin=new Thickness(3,1,3,3)};
        var timeline=new DockPanel();
        videoTime=Text("",true);videoTime.VerticalAlignment=VerticalAlignment.Center;
        DockPanel.SetDock(videoTime,Dock.Right);timeline.Children.Add(videoTime);
        videoSeek=new Slider{Minimum=0,Maximum=1,IsMoveToPointEnabled=true,VerticalAlignment=VerticalAlignment.Center,Margin=new Thickness(3,0,10,0)};
        videoSeek.PreviewMouseLeftButtonDown+=(_,_)=>seekingVideo=true;
        void ApplySeek(){if(!seekingVideo)return;seekingVideo=false;video?.Seek(videoSeek.Value);}
        videoSeek.AddHandler(Mouse.PreviewMouseUpEvent,new MouseButtonEventHandler((_,_)=>ApplySeek()),true);
        videoSeek.LostMouseCapture+=(_,_)=>ApplySeek();
        videoSeek.KeyUp+=(_,e)=>{if(e.Key is Key.Left or Key.Right or Key.Home or Key.End)video?.Seek(videoSeek.Value);};
        timeline.Children.Add(videoSeek);
        var actions=new WrapPanel();
        videoPlay=Button("▶ Play",ToggleVideo);videoPlay.Style=(Style)FindResource("AccentButton");
        videoStop=Button("■ Stop",StopVideo);
        videoSend=CommandButton("PresenterSendCaption",ShowVideo);
        videoHide=CommandButton("BibleClearCaption",HideVideo);
        videoSound=Button("",()=>{videoMuted=!videoMuted;if(video!=null)video.Muted=videoMuted;RefreshVideo();});
        foreach(var b in new[]{videoPlay,videoStop,videoSend,videoHide,videoSound})actions.Children.Add(b);
        videoCount=Text("");videoCount.FontWeight=FontWeights.SemiBold;videoCount.VerticalAlignment=VerticalAlignment.Center;
        var bar=new DockPanel{Margin=new Thickness(0,6,0,0)};
        var arrange=new WrapPanel();
        arrange.Children.Add(Button("↑",()=>MoveVideo(-1)));
        arrange.Children.Add(Button("↓",()=>MoveVideo(1)));
        arrange.Children.Add(Button(T("Убрать","Прибрати"),RemoveVideo));
        DockPanel.SetDock(arrange,Dock.Right);bar.Children.Add(arrange);bar.Children.Add(videoCount);
        videoList=new ListBox{Height=105,Margin=new Thickness(3),HorizontalContentAlignment=HorizontalAlignment.Stretch};
        ScrollViewer.SetHorizontalScrollBarVisibility(videoList,ScrollBarVisibility.Disabled);
        videoList.SelectionChanged+=(_,_)=>{
            if(refreshingVideo||videoList.SelectedIndex<0)return;
            state.VideoIndex=videoList.SelectedIndex;Schedule();LoadVideo();
        };
        videoList.MouseDoubleClick+=(_,_)=>{if(video==null)LoadVideo();};
        var add=new DockPanel();
        var local=Button(T("+ Файлы","+ Файли"),PickVideos);
        var link=Button("+ YouTube",AddVideoLink);
        DockPanel.SetDock(local,Dock.Left);DockPanel.SetDock(link,Dock.Right);
        videoLink=new TextBox{Margin=new Thickness(5,3,5,3),VerticalContentAlignment=VerticalAlignment.Center,ToolTip=T("Вставьте ссылку YouTube и нажмите Enter","Вставте посилання YouTube й натисніть Enter")};
        videoLink.KeyDown+=(_,e)=>{if(e.Key==Key.Enter){e.Handled=true;AddVideoLink();}};
        add.Children.Add(local);add.Children.Add(link);add.Children.Add(videoLink);
        videoRoot=Stack(header,videoSlot,timeline,actions,bar,add,videoList);
        videoRoot.Tag="VideoPlayer";videoRoot.AllowDrop=true;videoRoot.Background=Brushes.Transparent;
        videoRoot.PreviewDragOver+=(_,e)=>{if(e.Data.GetDataPresent(DataFormats.FileDrop)){e.Effects=DragDropEffects.Copy;e.Handled=true;}};
        videoRoot.PreviewDrop+=(_,e)=>{if(e.Data.GetData(DataFormats.FileDrop) is string[] files){AddVideos(files);e.Handled=true;}};

        center.Content=videoRoot;workScroll.ScrollToTop();
        RefreshVideoList();LoadVideo();ResizeVideo();
    }
    void ResizeVideo()
    {
        if(videoRoot==null)return;
        double height=Math.Max(200,Math.Min((workScroll.ActualWidth-36)*9/16,workScroll.ActualHeight-285));
        videoSlot.Height=Math.Min(520,height);
        videoList.Height=Math.Clamp(workScroll.ActualHeight-height-208,86,235);
    }
    void PickVideos()
    {
        var picker=new OpenFileDialog{Title=T("Добавить видео","Додати відео"),Multiselect=true,
            Filter=T("Видео","Відео")+"|*.mp4;*.webm;*.m4v;*.mov;*.wmv;*.mkv;*.avi;*.mpg;*.mpeg"};
        if(picker.ShowDialog(this)==true)AddVideos(picker.FileNames);
    }
    void AddVideoLink()
    {
        var id=SelectedVideo.ParseLink(videoLink.Text);
        if(id==null){status.Text=T("Вставьте ссылку на одно видео YouTube.","Вставте посилання на одне відео YouTube.");videoLink.Focus();return;}
        videoLink.Clear();AddVideos([VideoFiles.Link(id)]);videoList.Focus();
    }
    void AddVideos(string[] sources)
    {
        int first=-1;
        foreach(var source in sources)
        {
            if(!VideoFiles.IsPath(source)&&SelectedVideo.ParseLink(source)==null)continue;
            int index=VideoFiles.Add(state,source);
            if(first<0)first=index;
        }
        if(first<0){status.Text=T("Выберите видеофайл.","Оберіть відеофайл.");return;}
        bool keepPlaying=video is { Playing:true }||videoScreen!=null;
        if(!keepPlaying)state.VideoIndex=first;
        if(videoRoot==null)OpenVideoPane();
        else
        {
            RefreshVideoList();
            if(!keepPlaying&&(video==null||video.Source!=state.VideoPlaylist[first]))LoadVideo();
        }
        Persist();
        status.Text=T("В видеоплейлисте · ","У відеоплейлисті · ")+VideoFiles.Title(state.VideoPlaylist[first]);
    }
    async Task IncomingVideo(SelectedVideo item)
    {
        var key=(item.Account,item.ChatId,item.MessageId);
        if(telegramClosing||closingWindow||!pendingFiles.Add(key))return;
        var token=telegramLifetime.Token;
        try
        {
            status.Text=T("Подготовка видео…","Підготовка відео…");
            var source=await Task.Run(()=>VideoFiles.Import(TelegramDirectory,item,token),token);
            token.ThrowIfCancellationRequested();
            if(!closingWindow)AddVideos([source]);
        }
        catch(OperationCanceledException){}
        catch(Exception ex){ReportError(T("Не удалось открыть видео","Не вдалося відкрити відео"),ex);}
        finally{pendingFiles.Remove(key);}
    }
    void RefreshVideoList()
    {
        refreshingVideo=true;
        try
        {
            videoList.Items.Clear();
            int number=0;
            foreach(string path in state.VideoPlaylist)
            {
                var row=new DockPanel{Margin=new Thickness(4,2,4,2),ToolTip=path};
                var type=Text(SelectedVideo.ParseLink(path)!=null?"YouTube":Path.GetExtension(path)[1..].ToUpperInvariant(),true);
                type.Margin=new Thickness(8,0,2,0);DockPanel.SetDock(type,Dock.Right);row.Children.Add(type);
                row.Children.Add(new TextBlock{Text=(++number).ToString("00")+"    "+VideoFiles.Title(path),TextTrimming=TextTrimming.CharacterEllipsis});
                var menu=new ContextMenu();MusicSourceMenu(menu,path,true);row.ContextMenu=menu;
                videoList.Items.Add(row);
            }
            videoList.SelectedIndex=state.VideoIndex;
            if(videoList.SelectedItem!=null)videoList.ScrollIntoView(videoList.SelectedItem);
            videoCount.Text=T("Видеоплейлист","Відеоплейлист")+"  ·  "+number;
        }
        finally{refreshingVideo=false;}
    }
    void MoveVideo(int by)
    {
        int i=state.VideoIndex,j=i+by;var list=state.VideoPlaylist;
        if(i<0||j<0||j>=list.Count)return;
        (list[i],list[j])=(list[j],list[i]);state.VideoIndex=j;
        RefreshVideoList();Persist();
    }
    void RemoveVideo()
    {
        if(state.VideoIndex<0)return;
        state.VideoPlaylist.RemoveAt(state.VideoIndex);
        state.VideoIndex=Math.Min(state.VideoIndex,state.VideoPlaylist.Count-1);
        RefreshVideoList();LoadVideo();Persist();
    }
    bool HandleVideoKey(KeyEventArgs e)
    {
        if(videoRoot==null)return false;
        if(videoScreen!=null&&MatchesBinding(state.ClearKey,e)){HideVideo();return true;}
        if(IsTextEditing(e.OriginalSource as DependencyObject))return false;
        if(MatchesBinding(state.ClearKey,e)){HideVideo();return true;}
        if(MatchesBinding(state.SendKey,e)){if(!e.IsRepeat)ShowVideo();return true;}
        if(e.Key!=Key.Space||Keyboard.Modifiers!=ModifierKeys.None||!videoRoot.IsKeyboardFocusWithin)return false;
        if(!e.IsRepeat)ToggleVideo();return true;
    }
}
