// SPDX-License-Identifier: GPL-3.0-only
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;

namespace ServiceCenter;

public sealed partial class MainWindow
{
    Window? videoScreen;
    DisplayInfo? videoDisplay;
    void VideoMessage(string value,bool retry=false)
    {
        var label=Text(value);label.Foreground=Brushes.White;label.TextAlignment=TextAlignment.Center;
        var box=Stack(label);box.VerticalAlignment=VerticalAlignment.Center;
        if(retry)
        {
            var button=Button(T("Повторить","Повторити"),LoadVideo);
            button.HorizontalAlignment=HorizontalAlignment.Center;box.Children.Add(button);
        }
        videoSlot.Child=box;
    }
    void LoadVideo()
    {
        if(videoRoot==null)return;
        ReleaseVideo();
        if(state.VideoIndex<0)
        {
            videoTitle.Text=T("Видеоплеер","Відеоплеєр");
            VideoMessage(T("Перетащите видео сюда или добавьте ссылку YouTube","Перетягніть відео сюди або додайте посилання YouTube"));
            RefreshVideo();return;
        }
        string source=state.VideoPlaylist[state.VideoIndex];
        videoTitle.Text=VideoFiles.Title(source);
        if(VideoFiles.IsPath(source)&&!File.Exists(source))
        {
            VideoMessage(T("Файл не найден. Проверьте подключение диска.","Файл не знайдено. Перевірте підключення диска."),true);
            RefreshVideo();return;
        }
        var session=video=new VideoSession(source,Path.Combine(store.DirectoryPath,"video")){Muted=videoMuted,UseComposition=!state.VideoCompatibility};
        VideoMessage(T("Открытие видео…","Відкриття відео…"));
        session.Preview+=element=>{if(video==session)videoSlot.Child=element;};
        session.Progress+=()=>{if(session==video)RefreshVideoTime();};
        session.Changed+=()=>
        {
            if(video!=session)return;
            if(session.Playing)StopMusicForVideo();
            RefreshVideo();
        };
        session.Ended+=()=>
        {
            if(video!=session)return;
            StopVideo();
            status.Text=T("Видео завершено","Відео завершено");
        };
        session.Failed+=reason=>Dispatcher.BeginInvoke(()=>
        {
            if(video!=session)return;
            ReleaseVideo();
            string message=reason=="composition"?T("Не удалось вывести видео. Включите режим совместимости в настройках экрана вывода.","Не вдалося показати відео. Увімкніть режим сумісності в налаштуваннях екрана виведення."):
                reason=="runtime"?T("Для просмотра нужен Microsoft Edge WebView2 Runtime.","Для перегляду потрібен Microsoft Edge WebView2 Runtime."):
                session.Online?T("YouTube недоступен. Проверьте сеть и разрешение на встроенный просмотр.","YouTube недоступний. Перевірте мережу та дозвіл на вбудований перегляд."):
                T("Не удалось воспроизвести видео. Проверьте файл и кодеки или выберите MP4 (H.264).","Не вдалося відтворити відео. Перевірте файл і кодеки або виберіть MP4 (H.264).");
            VideoMessage(message,true);RefreshVideo();status.Text=message;
        });
        RefreshVideo();session.Open();
    }
    void ReleaseVideo()
    {
        var old=video;video=null;
        RemoveVideoScreen(false);
        var view=videoSlot.Child as VideoView;
        videoSlot.Child=null;view?.Dispose();old?.Dispose();seekingVideo=false;
    }
    void StopMusicForVideo()
    {
        if(MusicPlaying||MusicPaused||musicOnline!=null)StopMusic();
    }
    void ToggleVideo()
    {
        if(video is not {Ready:true})return;
        if(video.Playing)video.Pause();
        else{StopMusicForVideo();video.Play();}
    }
    void StopVideo()
    {
        RemoveVideoScreen(true);
        video?.Stop();RefreshVideo();
    }
    void HideVideo()
    {
        if(videoScreen!=null){video?.Pause();RemoveVideoScreen(true);}
        else output?.Clear();
        RefreshVideo();
    }
    void RefreshVideo()
    {
        if(videoRoot==null)return;
        bool readyToPlay=video?.Ready==true,live=videoScreen!=null;
        videoBadge.Text=live?T("● На экране","● На екрані"):T("Предпросмотр","Попередній перегляд");
        videoBadge.Foreground=live?accent:muted;
        videoPlay.Content=video?.Playing==true?"Ⅱ Pause":"▶ Play";
        videoPlay.IsEnabled=videoStop.IsEnabled=videoSound.IsEnabled=readyToPlay;
        videoSend.IsEnabled=readyToPlay&&!live;
        videoHide.IsEnabled=live||output?.Live==true;
        videoSound.Content=videoMuted?T("Включить звук","Увімкнути звук"):T("Без звука","Без звуку");
        RefreshVideoTime();
    }
    void RefreshVideoTime()
    {
        double time=video?.Position??0,total=video?.Duration??0;
        bool readyToPlay=video?.Ready==true;
        if(!seekingVideo)
        {
            videoSeek.IsEnabled=readyToPlay&&total>0;videoSeek.Maximum=Math.Max(1,total);
            videoSeek.Value=Math.Clamp(time,0,videoSeek.Maximum);
        }
        static string Clock(double value)=>TimeSpan.FromSeconds(Math.Clamp(value,0,359999)).ToString(value>=3600?@"hh\:mm\:ss":@"mm\:ss");
        videoTime.Text=Clock(seekingVideo?videoSeek.Value:time)+" / "+Clock(total);
    }
    void ShowVideo()
    {
        if(videoScreen!=null||video is not {Ready:true} session)return;
        var screen=OutputDisplays().FirstOrDefault(d=>!d.Primary&&d.Device==state.OutputDevice);
        if(screen==null||outputDeviceLost||output?.Connected!=true)
        {
            status.Text=T("Подключите второй экран и выберите его в настройках. Видео осталось в предпросмотре.",
                "Підключіть другий екран і виберіть його в налаштуваннях. Відео залишилося в попередньому перегляді.");
            return;
        }
        try
        {
            var window=videoScreen=new Window{Title="ServiceCenter Video",WindowStyle=WindowStyle.None,ResizeMode=ResizeMode.NoResize,
                ShowInTaskbar=false,ShowActivated=false,Background=Brushes.Black,Left=-30000,Top=-30000,Width=1,Height=1};
            videoDisplay=screen;
            window.Closed+=(_,_)=>{
                if(window!=videoScreen)return;
                video?.Pause();RemoveVideoScreen(true,true);RefreshVideo();
            };
            if(session.SingleSurface)
            {
                var media=videoSlot.Child;videoSlot.Child=null;
                window.Content=media;
                VideoMessage(T("Видео на проекторе. Управление доступно здесь.","Відео на проєкторі. Керування доступне тут."));
            }
            else window.Content=session.Mirror();
            output.Clear();
            OutputWindow.PlaceSurface(window,screen,true);
            RefreshVideo();status.Text=T("Видео на экране","Відео на екрані");
        }
        catch(Exception ex)
        {
            RemoveVideoScreen(true);RefreshVideo();
            ReportError(T("Не удалось вывести видео","Не вдалося вивести відео"),ex);
        }
    }
    void RemoveVideoScreen(bool restore,bool closed=false)
    {
        if(videoScreen is not Window window)return;
        videoScreen=null;videoDisplay=null;
        var content=window.Content as UIElement;window.Content=null;
        if(restore&&video?.SingleSurface==true&&content!=null)videoSlot.Child=content;
        if(content is VideoView view)view.Dispose();
        if(!closed)window.Close();
        status.Text=T("Показ видео выключен","Показ відео вимкнено");
    }
    void CheckVideoScreen()
    {
        if(videoScreen==null)return;
        if(output?.Connected!=true||output.Live||!OutputDisplays().Any(d=>!d.Primary&&d==videoDisplay))
        {
            HideVideo();status.Text=T("Показ видео остановлен. Проверьте экран вывода.","Показ відео зупинено. Перевірте екран виведення.");
        }
    }
}
