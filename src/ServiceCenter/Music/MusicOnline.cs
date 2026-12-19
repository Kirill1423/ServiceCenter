// SPDX-License-Identifier: GPL-3.0-only
using System.IO;
using System.Windows;
using System.Windows.Controls;
using ServiceCenter.Telegram.Unigram;

namespace ServiceCenter;

public sealed partial class MainWindow
{
    readonly DockPanel musicWorkspace=new();
    readonly Border musicMiniDock=new(){Visibility=Visibility.Collapsed,Tag="MusicMiniDock",Height=208};
    readonly Border musicMiniSlot=new(){MaxWidth=370};
    VideoSession? musicOnline;
    string? musicLink;
    bool playWhenReady,onlinePaused,waitingForPlay;
    string? CurrentMusicPath=>musicLink??music.Path;
    bool MusicPlaying=>musicLink==null?music.IsPlaying:musicOnline?.Playing==true||playWhenReady||waitingForPlay;
    bool MusicPaused=>musicLink==null?music.IsPaused:onlinePaused;
    static bool SameTrack(string? a,string? b)=>string.Equals(a,b,SelectedVideo.ParseLink(a)==null?StringComparison.OrdinalIgnoreCase:StringComparison.Ordinal);
    static bool LocalMusicVideo(string? path)=>SelectedVideo.Supported(Path.GetFileName(path));
    static bool HasMusicSource(string source)=>SelectedVideo.ParseLink(source)!=null||File.Exists(source);
    UIElement MusicWorkspace()
    {
        Detach(musicWorkspace);
        if(!musicWorkspace.Children.Contains(musicMiniDock))
        {
            var dock=new DockPanel();
            var controls=new StackPanel{Width=104,VerticalAlignment=VerticalAlignment.Center};
            controls.Children.Add(Text("YouTube"));
            controls.Children.Add(Button("▶ / Ⅱ",()=>{if(MusicPlaying)PauseMusic();else PlayMusic();}));
            controls.Children.Add(Button("■ Stop",StopMusic));
            controls.Children.Add(Button("×",CloseMusicMini));
            DockPanel.SetDock(controls,Dock.Right);dock.Children.Add(controls);dock.Children.Add(musicMiniSlot);
            musicMiniDock.Child=dock;DockPanel.SetDock(musicMiniDock,Dock.Bottom);
            musicWorkspace.Children.Add(musicMiniDock);
            musicWorkspace.SizeChanged+=(_,_)=>{
                controls.Visibility=musicWorkspace.ActualWidth>=330?Visibility.Visible:Visibility.Collapsed;
                if(musicOnline!=null&&!CanDisplayMusicVideo())CloseMusicMini();
            };
            StateChanged+=(_,_)=>{if(WindowState==WindowState.Minimized&&musicOnline!=null)CloseMusicMini();};
            IsVisibleChanged+=(_,_)=>{if(!IsVisible&&musicOnline!=null)CloseMusicMini();};
        }
        if(!musicWorkspace.Children.Contains(workScroll))musicWorkspace.Children.Add(workScroll);
        return musicWorkspace;
    }
    bool CanDisplayMusicVideo()=>IsVisible&&WindowState!=WindowState.Minimized&&musicWorkspace.ActualWidth>=200&&musicWorkspace.ActualHeight>=208;
    void CloseMusicMini()
    {
        var old=musicOnline;musicOnline=null;playWhenReady=waitingForPlay=onlinePaused=false;
        musicMiniSlot.Child=null;musicMiniDock.Visibility=Visibility.Collapsed;old?.Dispose();
        if(musicLink!=null)musicNotice="";
        UpdateMusic();
    }
    void PlayMusic()
    {
        if(musicLink==null){MusicAction(music.Play);return;}
        if(!CanDisplayMusicVideo()){musicNotice=T("Увеличьте область докладчика для YouTube.","Збільште область доповідача для YouTube.");UpdateMusic();return;}
        if(musicOnline!=null)
        {
            if(musicOnline.Ready){waitingForPlay=true;musicOnline.Play();}
            else playWhenReady=true;
            return;
        }
        musicMiniDock.Visibility=Visibility.Visible;
        var session=musicOnline=new VideoSession(musicLink,Path.Combine(store.DirectoryPath,"video"));
        musicNotice=T("Загрузка YouTube…","Завантаження YouTube…");playWhenReady=true;
        session.Preview+=view=>{if(session==musicOnline)musicMiniSlot.Child=view;};
        session.Changed+=()=>
        {
            if(session!=musicOnline||!session.Ready)return;
            if(playWhenReady)
            {
                playWhenReady=false;waitingForPlay=true;musicNotice="";session.Play();
            }
            if(session.Playing){waitingForPlay=false;onlinePaused=false;}
            else if(!waitingForPlay&&session.Position>0)onlinePaused=true;
            UpdateMusic();
        };
        session.Ended+=()=>Dispatcher.BeginInvoke(()=>
        {
            if(session!=musicOnline)return;
            CloseMusicMini();AdvanceMusic(1,true);
        });
        session.Failed+=reason=>Dispatcher.BeginInvoke(()=>
        {
            if(session!=musicOnline)return;
            CloseMusicMini();
            musicNotice=reason=="runtime"?T("Для YouTube нужен Microsoft Edge WebView2 Runtime.","Для YouTube потрібен Microsoft Edge WebView2 Runtime."):
                T("YouTube недоступен. Проверьте сеть и разрешение на встроенный просмотр.","YouTube недоступний. Перевірте мережу й дозвіл на вбудований перегляд.");
            ShowNotice(NoticeLevel.Warning,"YouTube",musicNotice);UpdateMusic();
        });
        session.Open();UpdateMusic();
    }
    void PauseMusic()
    {
        if(musicLink==null){MusicAction(music.Pause);return;}
        playWhenReady=waitingForPlay=false;onlinePaused=musicOnline!=null;musicNotice="";musicOnline?.Pause();UpdateMusic();
    }
    void StopMusic()
    {
        if(musicLink==null)MusicAction(music.Stop);
        else CloseMusicMini();
    }
}
