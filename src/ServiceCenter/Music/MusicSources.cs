// SPDX-License-Identifier: GPL-3.0-only
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using Microsoft.Win32;
using ServiceCenter.Telegram.Unigram;

namespace ServiceCenter;
public sealed partial class MainWindow
{
    string MusicFilter=>T("Аудио и видео","Аудіо та відео")+"|*.mp3;*.wav;*.flac;*.ogg;*.m4a;*.aac;*.wma;*.aif;*.aiff;*.mp4;*.webm;*.m4v;*.mov;*.mkv;*.avi;*.wmv;*.mpg;*.mpeg";
    string MusicTitle(string path)=>LocalMusicVideo(path)?T("Звук видео · ","Звук відео · ")+Path.GetFileName(path):VideoFiles.Title(path);
    void AddMusicFiles()
    {
        var dialog=new OpenFileDialog{Filter=MusicFilter,Multiselect=true};
        if(dialog.ShowDialog(this)==true)AddMusicSources(dialog.FileNames);
    }
    void AddMusicSources(string[] paths)
    {
        if(paths.Length==0||closingWindow)return;
        if(ActivePlaylist==null)
        {
            var playlist=new MusicPlaylist{Name=T("Моя музыка","Моя музика")};
            state.MusicPlaylists.Add(playlist);state.MusicPlaylistId=playlist.Id;
        }
        var tracks=ActivePlaylist!.Tracks;
        int first=tracks.Count;
        tracks.AddRange(paths);musicPlayed.Clear();
        if(!MusicPlaying&&!MusicPaused)
        {
            SelectMusic(paths[0]);
            if(SameTrack(CurrentMusicPath,paths[0]))musicIndex=first;
        }
        state.MusicPlaylistsExpanded=true;Persist();
        if(videoScreen==null&&video?.Playing!=true)Presenter();
        status.Text=T("Добавлено в плейлист · ","Додано до плейлиста · ")+paths.Length;
        if(musicPanel?.IsVisible==true)
        {
            musicPanel.BringIntoView();
            if(musicTracks?.SelectedItem!=null)musicTracks.ScrollIntoView(musicTracks.SelectedItem);
        }
    }
    async Task IncomingMusic(SelectedMaterial message)
    {
        if(message.Kind=="musicLink"){AddMusicSources([VideoFiles.Link(message.PathOrText)]);return;}
        var roots=state.Roots.ToArray();var location=MaterialDirectory;var token=preparationLifetime.Token;
        try
        {
            var item=await Task.Run(()=>MaterialFiles.Import(message.PathOrText,roots,location,message.Name,token),token);
            if(!closingWindow)AddMusicSources([item.Source]);
        }
        catch(OperationCanceledException)when(token.IsCancellationRequested){}
        catch(Exception error){if(!closingWindow)ReportError(T("Не удалось добавить трек из Telegram","Не вдалося додати трек із Telegram"),error);}
    }
    void MusicLinkEditor(bool attach)
    {
        var input=new TextBox{Tag="MusicLinkInput",MaxLength=4096,Margin=new Thickness(3)};
        var error=Text("",true);
        void Save()
        {
            if(SelectedVideo.ParseLink(input.Text) is not string id)
            {error.Text=T("Укажите ссылку на один ролик YouTube.","Укажіть посилання на одне відео YouTube.");return;}
            string link=VideoFiles.Link(id);
            if(attach)BindMusicSource(link);else AddMusicSources([link]);
        }
        input.KeyDown+=(_,e)=>{if(e.Key==Key.Enter){e.Handled=true;Save();}};
        var save=Button(attach?T("Прикрепить к песне","Прикріпити до пісні"):T("Добавить в плейлист","Додати до плейлиста"),Save);
        save.Style=(Style)FindResource("AccentButton");save.Tag="MusicLinkSave";
        var buttons=new WrapPanel();buttons.Children.Add(save);buttons.Children.Add(Button(T("Назад","Назад"),Presenter));
        center.Content=Stack(Text(T("Музыка · ссылка YouTube","Музика · посилання YouTube")),input,
            Text(T("После Play ролик откроется только у оператора. Слайды останутся на экране.",
                "Після Play відео відкриється лише в оператора. Слайди залишаться на екрані."),true),error,buttons);
        input.Focus();
    }
    void BindMusicSource(string path)
    {
        try{AttachSongTrack(path);}
        catch(Exception error){ReportError(T("Не удалось прикрепить трек","Не вдалося прикріпити трек"),error);}
    }
    async void ExportMusic(string source)
    {
        if(!LocalMusicVideo(source))return;
        var dialog=new SaveFileDialog{Filter="WAV · PCM 16 bit|*.wav",DefaultExt=".wav",OverwritePrompt=true,
            FileName=Path.GetFileNameWithoutExtension(source)+".wav"};
        if(dialog.ShowDialog(this)!=true)return;
        var token=preparationLifetime.Token;
        try
        {
            status.Text=T("Сохранение звука…","Збереження звуку…");
            await MusicAudio.ExportWaveAsync(source,dialog.FileName,token);
            if(!closingWindow)status.Text=T("Звук сохранён · ","Звук збережено · ")+dialog.FileName;
        }
        catch(OperationCanceledException)when(token.IsCancellationRequested){}
        catch(Exception error){if(!closingWindow)ReportError(T("Не удалось сохранить звук","Не вдалося зберегти звук"),error);}
    }
    void MusicSourceMenu(ContextMenu menu,string path,bool add)
    {
        if(add)MaterialChoice(menu,T("В музыкальный плеер","До музичного плеєра"),()=>AddMusicSources([path]));
        if(state.OpenSong!=null&&!state.BiblePreviewActive)
            MaterialChoice(menu,T("Прикрепить к текущей песне","Прикріпити до поточної пісні"),()=>BindMusicSource(path));
        if(LocalMusicVideo(path))MaterialChoice(menu,T("Извлечь звук в WAV…","Видобути звук у WAV…"),()=>ExportMusic(path));
    }
}
