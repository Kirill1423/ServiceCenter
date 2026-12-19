using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using ServiceCenter.Telegram.Unigram;

namespace ServiceCenter;

public sealed class MusicWaveform:FrameworkElement
{
    public float[] Peaks {get;set;}=Array.Empty<float>();
    public double Progress {get;set;}
    public Brush WaveBrush {get;set;}=Brushes.Teal;
    public Brush RailBrush {get;set;}=Brushes.Black;
    public event Action<double>? SeekRequested;
    double dragPosition;
    public MusicWaveform()
    {
        Height=32;Cursor=Cursors.Hand;ClipToBounds=true;
        MouseLeftButtonDown+=(_,e)=>{CaptureMouse();PreviewSeek(e);e.Handled=true;};
        MouseMove+=(_,e)=>{if(IsMouseCaptured)PreviewSeek(e);};
        MouseLeftButtonUp+=(_,e)=>{if(IsMouseCaptured){PreviewSeek(e);ReleaseMouseCapture();SeekRequested?.Invoke(dragPosition);e.Handled=true;}};
    }
    void PreviewSeek(MouseEventArgs e){if(ActualWidth>0){dragPosition=Math.Clamp(e.GetPosition(this).X/ActualWidth,0,1);InvalidateVisual();}}
    protected override void OnRender(DrawingContext drawing)
    {
        drawing.DrawRectangle(RailBrush,null,new Rect(RenderSize));
        if(Peaks.Length==0)return;
        var pen=new Pen(WaveBrush,1);
        for(int x=0;x<(int)ActualWidth;x+=2)
        {
            int from=(int)(x/ActualWidth*Peaks.Length),to=Math.Min(Peaks.Length,(int)((x+2)/ActualWidth*Peaks.Length)+1);
            float peak=0;for(int i=from;i<to;i++)peak=Math.Max(peak,Peaks[i]);
            double h=Math.Max(1,peak*(ActualHeight-6)/2);
            drawing.DrawLine(pen,new Point(x,ActualHeight/2-h),new Point(x,ActualHeight/2+h));
        }
        double position=Math.Clamp(IsMouseCaptured?dragPosition:Progress,0,1)*ActualWidth;
        drawing.DrawLine(new Pen(Brushes.Orange,2),new Point(position,0),new Point(position,ActualHeight));
    }
}

public sealed partial class MainWindow
{
    MusicEngine music=null!;
    readonly DispatcherTimer musicTimer=new(){Interval=TimeSpan.FromMilliseconds(200)};
    CancellationTokenSource? musicWaveCancel;
    float[] musicPeaks=Array.Empty<float>();
    string musicNotice="";
    TextBlock? musicLabel,musicTime;
    MusicWaveform? musicWave;
    ListBox? musicTracks;
    int musicIndex=-1;
    readonly HashSet<int> musicPlayed=new();
    bool buildingMusic,closingMusic;
    MusicPlaylist? ActivePlaylist=>state.MusicPlaylists.FirstOrDefault(p=>p.Id==state.MusicPlaylistId);
    void InitMusic()
    {
        music=new MusicEngine(callbackContext:new DispatcherSynchronizationContext(Dispatcher));
        music.Ended+=()=>AdvanceMusic(1,true);
        music.Failed+=message=>{musicNotice=T("Ошибка звука: ","Помилка звуку: ")+message;ShowNotice(NoticeLevel.Error,T("Ошибка звука","Помилка звуку"),message);UpdateMusic();};
        musicTimer.Tick+=(_,_)=>UpdateMusic();musicTimer.Start();
        Closed+=(_,_)=>{closingMusic=true;musicWaveCancel?.Cancel();musicTimer.Stop();CloseMusicMini();music.Dispose();};
        // Restore the last selection, always stopped.
        Loaded+=(_,_)=>{if(state.MusicTrack is string path&&HasMusicSource(path))SelectMusic(path);};
    }
    void MusicAction(Action action)
    {
        try{action();musicNotice="";}
        catch(Exception e){musicNotice=T("Не удалось воспроизвести: ","Не вдалося відтворити: ")+e.Message;ReportError(T("Не удалось воспроизвести трек","Не вдалося відтворити трек"),e);}
        UpdateMusic();
    }
    void SelectMusic(string path){musicPlayed.Clear();LoadMusic(path);}
    async void LoadMusic(string path)
    {
        try
        {
            var id=SelectedVideo.ParseLink(path);
            if(id!=null)music.Unload();else music.Load(path);
            CloseMusicMini();
            musicLink=id==null?null:VideoFiles.Link(id);state.MusicTrack=CurrentMusicPath;
        }
        catch(Exception error)
        {
            var message=LocalMusicVideo(path)?T("Проверьте звуковую дорожку и кодеки Windows.","Перевірте звукову доріжку й кодеки Windows."):
                T("Не удалось открыть аудиофайл","Не вдалося відкрити аудіофайл");
            musicNotice=message;ReportError(message,error);UpdateMusic();return;
        }
        musicIndex=ActivePlaylist?.Tracks.FindIndex(p=>SameTrack(p,CurrentMusicPath))??-1;
        musicWaveCancel?.Cancel();musicPeaks=[];musicNotice="";UpdateMusic();Schedule();
        if(musicLink!=null)return;
        using var cancellation=musicWaveCancel=new();
        try
        {
            var peaks=await Task.Run(()=>MusicAudio.Peaks(path,cancellation.Token));
            if(cancellation.IsCancellationRequested||closingMusic)return;
            musicPeaks=peaks;UpdateMusic();
        }
        catch(OperationCanceledException){}
        catch(Exception){if(!cancellation.IsCancellationRequested&&!closingMusic)musicNotice=T("Волна недоступна","Хвиля недоступна");}
        finally{if(musicWaveCancel==cancellation)musicWaveCancel=null;}
    }
    void OfferSongTrack(string path)
    {
        if(!MusicPlaying&&!MusicPaused&&state.SongTracks.TryGetValue(path,out string? track))SelectMusic(track);
    }
    void AdvanceMusic(int direction,bool ended=false)
    {
        if(ended&&state.MusicRepeat=="one"){if(musicLink==null)MusicAction(()=>music.Seek(TimeSpan.Zero));PlayMusic();return;}
        var tracks=ActivePlaylist?.Tracks;
        if(tracks==null||tracks.Count==0)return;
        if(ended&&(musicIndex<0||musicIndex>=tracks.Count||!SameTrack(CurrentMusicPath,tracks[musicIndex])))return;
        int index=musicIndex;
        if(state.MusicShuffle&&tracks.Count>1)
        {
            if(musicIndex>=0)musicPlayed.Add(musicIndex);
            var candidates=Enumerable.Range(0,tracks.Count).Where(i=>!musicPlayed.Contains(i)).ToArray();
            if(candidates.Length==0)
            {
                if(ended&&state.MusicRepeat!="all")return;
                musicPlayed.Clear();
                candidates=Enumerable.Range(0,tracks.Count).Where(i=>i!=musicIndex).ToArray();
            }
            index=candidates[Random.Shared.Next(candidates.Length)];
        }
        else index+=direction;
        if(index<0||index>=tracks.Count)
        {
            if(ended&&state.MusicRepeat!="all")return;
            index=(index+tracks.Count)%tracks.Count;
        }
        bool play=ended||MusicPlaying;
        if(!HasMusicSource(tracks[index])){musicNotice=T("Файл не найден: ","Файл не знайдено: ")+Path.GetFileName(tracks[index]);UpdateMusic();return;}
        LoadMusic(tracks[index]);if(!SameTrack(CurrentMusicPath,tracks[index]))return;musicIndex=index;
        if(play)PlayMusic();
        if(musicTracks!=null&&musicIndex<musicTracks.Items.Count)
        {
            buildingMusic=true;musicTracks.SelectedIndex=musicIndex;buildingMusic=false;
            if(musicTracks.IsVisible)musicTracks.ScrollIntoView(musicTracks.SelectedItem);
        }
    }
    void BindMusic()
    {
        if(state.OpenSong==null||state.BiblePreviewActive)return;
        var dialog=new Microsoft.Win32.OpenFileDialog{Filter=MusicFilter};
        if(dialog.ShowDialog(this)==true)BindMusicSource(dialog.FileName);
    }
    void AttachSongTrack(string path)
    {
        if(state.OpenSong==null||state.BiblePreviewActive)return;
        if(SelectedVideo.ParseLink(path) is string id)path=VideoFiles.Link(id);
        else
        {
            path=Path.GetFullPath(path);
            using var audio=MusicAudio.Open(path);
            if(audio.TotalTime<=TimeSpan.Zero)throw new InvalidDataException(T("Аудиофайл пуст.","Аудіофайл порожній."));
        }
        SelectMusic(path);
        if(!SameTrack(CurrentMusicPath,path))return;
        state.SongTracks[state.OpenSong]=path;RefreshQueue();Persist();Presenter();
    }
    UIElement SongTrackAttachment()
    {
        var row=new WrapPanel{Tag="SongTrackAttachment",Margin=new Thickness(0,4,0,4)};
        if(state.OpenSong==null||state.BiblePreviewActive){row.Visibility=Visibility.Collapsed;return row;}
        bool bound=state.SongTracks.TryGetValue(state.OpenSong,out string? track);
        row.Children.Add(Button(bound?T("Заменить трек…","Замінити трек…"):T("Прикрепить трек…","Прикріпити трек…"),BindMusic));
        var menu=new ContextMenu();
        MaterialChoice(menu,T("Прикрепить ссылку YouTube…","Прикріпити посилання YouTube…"),()=>MusicLinkEditor(true));
        MaterialChoice(menu,T("Прикрепить выбранный трек","Прикріпити вибраний трек"),()=>{if(CurrentMusicPath!=null)BindMusicSource(CurrentMusicPath);});
        if(bound)
        {
            row.Children.Add(new TextBlock{Text=MusicTitle(track!),Foreground=muted,MaxWidth=240,TextTrimming=TextTrimming.CharacterEllipsis,VerticalAlignment=VerticalAlignment.Center,Margin=new Thickness(6,0,6,0)});
            MaterialChoice(menu,T("Отвязать трек","Відв’язати трек"),()=>{state.SongTracks.Remove(state.OpenSong!);RefreshQueue();Persist();Presenter();});
        }
        var more=Button("⋯",()=>{});more.ToolTip=T("YouTube и другие варианты","YouTube та інші варіанти");
        more.ContextMenu=menu;more.Click+=(_,_)=>{menu.PlacementTarget=more;menu.IsOpen=true;};row.Children.Add(more);
        return row;
    }
    void EditPlaylist(bool create)
    {
        var playlist=ActivePlaylist;
        if(!create&&playlist==null)return;
        var name=new TextBox{Text=create?"":playlist!.Name,Margin=new Thickness(3),MaxLength=100};
        center.Content=Stack(Text(create?T("Новый плейлист","Новий плейлист"):T("Название плейлиста","Назва плейлиста")),name,
            Button(T("Сохранить","Зберегти"),()=>
            {
                if(string.IsNullOrWhiteSpace(name.Text))return;
                if(create){playlist=new MusicPlaylist();state.MusicPlaylists.Add(playlist);state.MusicPlaylistId=playlist.Id;}
                playlist!.Name=name.Text.Trim();Persist();Presenter();
            }),Button(T("Назад","Назад"),Presenter));
        name.Focus();
    }
    void MoveMusic(int delta)
    {
        var playlist=ActivePlaylist;int index=musicTracks?.SelectedIndex??-1,target=index+delta;
        if(playlist==null||index<0||target<0||target>=playlist.Tracks.Count)return;
        musicPlayed.Clear();
        (playlist.Tracks[index],playlist.Tracks[target])=(playlist.Tracks[target],playlist.Tracks[index]);
        if(musicIndex==index)musicIndex=target;else if(musicIndex==target)musicIndex=index;
        Persist();Presenter();musicTracks!.SelectedIndex=target;
    }
    void MusicSettings(StackPanel form)
    {
        form.Children.Add(Text(T("Повтор","Повтор")));
        var repeat=new ComboBox{ItemsSource=new[]{T("Без повтора","Без повтору"),T("Повтор трека","Повтор треку"),T("Повтор плейлиста","Повтор плейлиста")},SelectedIndex=state.MusicRepeat=="one"?1:state.MusicRepeat=="all"?2:0,Margin=new Thickness(3)};
        repeat.SelectionChanged+=(_,_)=>{state.MusicRepeat=new[]{"none","one","all"}[Math.Max(0,repeat.SelectedIndex)];Schedule();};repeat.Tag="MusicRepeat";form.Children.Add(repeat);
        var shuffle=new CheckBox{Content=T("Перемешать","Перемішати"),IsChecked=state.MusicShuffle,Margin=new Thickness(5),VerticalAlignment=VerticalAlignment.Center};
        shuffle.Click+=(_,_)=>{musicPlayed.Clear();state.MusicShuffle=shuffle.IsChecked==true;Schedule();};shuffle.Tag="MusicShuffle";form.Children.Add(shuffle);
        form.Children.Add(Text(T("Выбор треков, управление плейлистами и воспроизведением доступны в докладчике.",
            "Вибір треків, керування плейлистами та відтворенням доступні в доповідачі."),true));
    }
    UIElement MusicPane()
    {
        buildingMusic=true;
        var panel=musicPanel=new StackPanel{Tag="MusicPlayer"};
        panel.Children.Add(Text(T("Музыка","Музика")));
        var title=new DockPanel();
        exportMusicButton=Button(T("Извлечь в WAV…","Видобути у WAV…"),()=>{if(CurrentMusicPath!=null)ExportMusic(CurrentMusicPath);});
        DockPanel.SetDock(exportMusicButton,Dock.Right);title.Children.Add(exportMusicButton);
        musicLabel=Text("");musicLabel.VerticalAlignment=VerticalAlignment.Center;musicLabel.TextWrapping=TextWrapping.NoWrap;
        musicLabel.TextTrimming=TextTrimming.CharacterEllipsis;title.Children.Add(musicLabel);panel.Children.Add(title);
        var buttons=new WrapPanel();
        var play=Button("▶ Play",PlayMusic);play.Style=(Style)FindResource("AccentButton");buttons.Children.Add(play);
        buttons.Children.Add(Button("Ⅱ Pause",PauseMusic));
        buttons.Children.Add(Button("■ Stop",StopMusic));
        buttons.Children.Add(Button("⏮",()=>AdvanceMusic(-1)));
        buttons.Children.Add(Button("⏭",()=>AdvanceMusic(1)));
        buttons.Children.Add(Button(T("+ Файлы","+ Файли"),AddMusicFiles));
        buttons.Children.Add(Button("+ YouTube",()=>MusicLinkEditor(false)));
        panel.Children.Add(buttons);
        musicWave=new MusicWaveform{WaveBrush=accent,RailBrush=bg,Margin=new Thickness(3)};
        musicWave.SeekRequested+=fraction=>MusicAction(()=>music.Seek(TimeSpan.FromSeconds(fraction*music.Duration.TotalSeconds)));
        panel.Children.Add(musicWave);musicTime=Text("");panel.Children.Add(musicTime);
        var playlistPanel=new StackPanel();
        var playlists=new ComboBox{ItemsSource=state.MusicPlaylists,SelectedItem=ActivePlaylist,Margin=new Thickness(3)};
        playlists.SelectionChanged+=(_,_)=>{if(buildingMusic)return;musicPlayed.Clear();state.MusicPlaylistId=(playlists.SelectedItem as MusicPlaylist)?.Id;musicIndex=ActivePlaylist?.Tracks.FindIndex(p=>SameTrack(p,CurrentMusicPath))??-1;Persist();Presenter();};
        playlistPanel.Children.Add(playlists);
        var actions=new WrapPanel();
        actions.Children.Add(Button(T("Плейлист +","Плейлист +"),()=>EditPlaylist(true)));
        actions.Children.Add(Button(T("Название","Назва"),()=>EditPlaylist(false)));
        actions.Children.Add(Button(T("Удалить плейлист","Видалити плейлист"),()=>{if(ActivePlaylist is not MusicPlaylist p)return;state.MusicPlaylists.Remove(p);state.MusicPlaylistId=state.MusicPlaylists.FirstOrDefault()?.Id;musicIndex=-1;Persist();Presenter();}));
        playlistPanel.Children.Add(actions);
        musicTracks=new ListBox{MaxHeight=100,MinHeight=50,Margin=new Thickness(3),ItemsSource=ActivePlaylist?.Tracks.Select(p=>new MusicTrackRow(p)).ToList()};
        musicTracks.SelectionChanged+=(_,_)=>{
            if(buildingMusic||musicTracks.SelectedItem is not MusicTrackRow row)return;
            SelectMusic(row.Path);
            if(SameTrack(CurrentMusicPath,row.Path))musicIndex=musicTracks.SelectedIndex;
            else {buildingMusic=true;musicTracks.SelectedIndex=musicIndex;buildingMusic=false;}
        };
        musicTracks.SelectedIndex=musicIndex;playlistPanel.Children.Add(musicTracks);
        var trackMenu=new ContextMenu();musicTracks.ContextMenu=trackMenu;
        trackMenu.Opened+=(_,_)=>{
            trackMenu.Items.Clear();
            if(musicTracks.SelectedItem is MusicTrackRow row)MusicSourceMenu(trackMenu,row.Path,false);
            if(trackMenu.Items.Count==0)trackMenu.IsOpen=false;
        };
        var edit=new WrapPanel();edit.Children.Add(Button("↑",()=>MoveMusic(-1)));edit.Children.Add(Button("↓",()=>MoveMusic(1)));
        edit.Children.Add(Button(T("Убрать трек","Прибрати трек"),()=>{int index=musicTracks.SelectedIndex;if(ActivePlaylist==null||index<0)return;musicPlayed.Clear();ActivePlaylist.Tracks.RemoveAt(index);if(index<musicIndex)musicIndex--;else if(index==musicIndex)musicIndex=-1;Persist();Presenter();}));
        playlistPanel.Children.Add(edit);
        var expand=new Expander{Header=T("Плейлисты","Плейлисти"),IsExpanded=state.MusicPlaylistsExpanded,Content=playlistPanel,Margin=new Thickness(3),Foreground=fg};
        expand.Expanded+=(_,_)=>{state.MusicPlaylistsExpanded=true;Schedule();};
        expand.Collapsed+=(_,_)=>{state.MusicPlaylistsExpanded=false;Schedule();};
        panel.Children.Add(expand);
        buildingMusic=false;UpdateMusic();return panel;
    }
    StackPanel? musicPanel;
    Button? exportMusicButton;
    void UpdateMusic()
    {
        if(music==null||closingMusic)return;
        if(exportMusicButton!=null)exportMusicButton.Visibility=LocalMusicVideo(CurrentMusicPath)?Visibility.Visible:Visibility.Collapsed;
        if(musicLabel!=null)musicLabel.Text=CurrentMusicPath==null?T("Трек не выбран","Трек не обрано"):MusicTitle(CurrentMusicPath);
        var position=musicLink==null?music.Position:TimeSpan.FromSeconds(musicOnline?.Position??0);
        var duration=musicLink==null?music.Duration:TimeSpan.FromSeconds(musicOnline?.Duration??0);
        if(musicTime!=null)musicTime.Text=$"{position:hh\\:mm\\:ss} / {duration:hh\\:mm\\:ss} · "+(MusicPlaying?T("Воспроизведение","Відтворення"):MusicPaused?T("Пауза","Пауза"):T("Остановлено","Зупинено"))+(musicNotice==""?"":" · "+musicNotice);
        if(musicWave!=null)
        {
            musicWave.Visibility=musicLink==null?Visibility.Visible:Visibility.Collapsed;
            musicWave.Peaks=musicPeaks;musicWave.Progress=duration.TotalSeconds>0?position.TotalSeconds/duration.TotalSeconds:0;musicWave.InvalidateVisual();
        }
    }
    sealed record MusicTrackRow(string Path){public override string ToString()=>LocalMusicVideo(Path)?System.IO.Path.GetFileName(Path):VideoFiles.Title(Path);}
}
