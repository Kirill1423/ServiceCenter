// SPDX-License-Identifier: GPL-3.0-only
using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using ServiceCenter.Telegram;
using ServiceCenter.Telegram.Unigram;
using Microsoft.Win32;

namespace ServiceCenter;

public sealed partial class MainWindow
{
    readonly SemaphoreSlim incomingFiles=new(1,1);
    readonly HashSet<(int,long,long)> pendingFiles=new();
    sealed record FileChoice(string Path,bool Save=false,string? Replace=null);
    sealed record LocalVersion(string Path,bool Queued)
    {
        public override string ToString() => System.IO.Path.GetFileName(Path)+"  ·  "+System.IO.Path.GetFileName(System.IO.Path.GetDirectoryName(Path));
    }

    async Task IncomingPresentation(SelectedPresentation item)
    {
        var key=(item.Account,item.ChatId,item.MessageId);
        if(telegramClosing||closingWindow||!pendingFiles.Add(key))return;
        var token=telegramLifetime.Token;
        try
        {
            status.Text=T("Подготовка вложения…","Підготовка вкладення…");
            var path=await Task.Run(()=>PresentationFiles.Cache(TelegramDirectory,item,token),token);
            LocalTelegramFile(path);
            token.ThrowIfCancellationRequested();
            if(item.ConvertSong){SongWorkbench([path]);return;}
            if(item.PowerPoint){await LaunchPowerPoint(path);return;}
            await QueueTelegramFile(path,true,token);
        }
        catch(OperationCanceledException){}
        catch(Exception e){if(!closingWindow)ReportError(T("Не удалось открыть вложение","Не вдалося відкрити вкладення"),e);}
        finally{pendingFiles.Remove(key);}
    }

    async Task<bool> QueueTelegramFile(string remote,bool present,CancellationToken token)
    {
        await incomingFiles.WaitAsync(token);
        try
        {
            var queue=state.SongQueue.ToArray();
            var lookup=await Task.Run(()=>
            {
                var key=PresentationFiles.Key(remote);
                var variants=new List<LocalVersion>();
                var seen=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                foreach(string file in queue.Concat(library.List().Where(s=>!s.Missing).Select(s=>s.Path)))
                {
                    token.ThrowIfCancellationRequested();
                    if(!seen.Add(file))continue;
                    bool queued=queue.Contains(file,StringComparer.OrdinalIgnoreCase);
                    if(!queued&&(key==""||PresentationFiles.Key(file)!=key))continue;
                    if(!File.Exists(file))continue;
                    if(queued)
                    {
                        try{if(PresentationFiles.SameFile(file,remote))return (existing:(string?)file,variants);}
                        catch(Exception ex)when(ex is IOException or UnauthorizedAccessException){}
                    }
                    if(key!=""&&PresentationFiles.Key(file)==key)variants.Add(new(file,queued));
                }
                return (existing:(string?)null,variants);
            },token);
            token.ThrowIfCancellationRequested();
            FileChoice? choice=lookup.existing!=null?new FileChoice(lookup.existing):
                lookup.variants.Count==0?new FileChoice(remote):
                ChoosePresentation(remote,lookup.variants,present,token);
            if(choice==null)return false;
            token.ThrowIfCancellationRequested();
            string chosen=choice.Path;
            if(choice.Save)
            {
                var saved=await SaveTelegramCopy(remote,token);
                if(saved==null)return false;
                if(chosen==remote)chosen=saved;
            }
            token.ThrowIfCancellationRequested();
            if(!File.Exists(chosen))throw new FileNotFoundException(T("Файл недоступен","Файл недоступний"),chosen);
            int index=state.SongQueue.FindIndex(path=>path.Equals(chosen,StringComparison.OrdinalIgnoreCase));
            bool changed=index<0;
            if(changed)
            {
                int replace=choice.Replace==null?-1:state.SongQueue.FindIndex(p=>p.Equals(choice.Replace,StringComparison.OrdinalIgnoreCase));
                if(replace>=0)
                {
                    index=replace;
                    if(state.SongTracks.TryGetValue(state.SongQueue[index],out var track))state.SongTracks.TryAdd(chosen,track);
                    state.SongQueue[index]=chosen;
                }
                else{index=state.SongQueue.Count;state.SongQueue.Add(chosen);}
                RefreshQueue();Persist();
            }
            if(present)
            {
                CloseSearch();
                if(!Layout.QueueVisible)ToggleWorkspacePanel("queue");
                queueList.SelectedIndex=index;
                if(queueList.SelectedItem!=null)queueList.ScrollIntoView(queueList.SelectedItem);
                if(string.Equals(state.OpenSong,chosen,StringComparison.OrdinalIgnoreCase)&&!state.BiblePreviewActive&&presenterDocument!=null)
                {
                    if(mode!="presenter")Switch("presenter");
                    status.Text=T("Песня уже открыта","Пісню вже відкрито");
                }
                else OpenPresenter(chosen);
            }
            else if(changed)SchedulePreparation(chosen);
            else status.Text=T("Песня уже в очереди","Пісня вже в черзі");
            return changed;
        }
        finally{incomingFiles.Release();}
    }

    async Task<string?> SaveTelegramCopy(string source,CancellationToken token)
    {
        string[] folders=state.Roots.Where(Directory.Exists).Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
        string? folder=folders.Length==1?folders[0]:null;
        if(folder==null)
        {
            var picker=new OpenFolderDialog{Title=T("Выберите папку библиотеки песен","Виберіть папку бібліотеки пісень"),InitialDirectory=folders.FirstOrDefault()??""};
            if(picker.ShowDialog(this)!=true)return null;
            folder=picker.FolderName;
            if(!folders.Any(root=>folder.Equals(root,StringComparison.OrdinalIgnoreCase)||folder.StartsWith(Path.TrimEndingDirectorySeparator(root)+Path.DirectorySeparatorChar,StringComparison.OrdinalIgnoreCase)))
            {
                if(MessageBox.Show(this,T("Подключить эту папку к поиску песен?","Підключити цю папку до пошуку пісень?"),T("Библиотека песен","Бібліотека пісень"),MessageBoxButton.YesNo,MessageBoxImage.Question)!=MessageBoxResult.Yes)return null;
                state.Roots.Add(folder);library.SetRoots(state.Roots);Persist();
            }
        }
        var saved=await Task.Run(()=>PresentationFiles.SaveCopy(source,folder,token),token);
        _=library.ScanAsync();
        status.Text=T("Сохранено в библиотеку · ","Збережено до бібліотеки · ")+Path.GetFileName(saved);
        return saved;
    }

    async Task LaunchPowerPoint(string path)
    {
        var command=await Task.Run(()=>PresentationFiles.PowerPointCommand(path));
        if(closingWindow)return;
        using var started=Process.Start(command)??throw new IOException(T("Не удалось запустить PowerPoint.","Не вдалося запустити PowerPoint."));
        status.Text=T("Открыто в PowerPoint · ","Відкрито в PowerPoint · ")+Path.GetFileName(path);
    }

    void AddPresentationCommands(ListBox list,ContextMenu menu)
    {
        var power=new MenuItem{Header=T("Открыть в PowerPoint","Відкрити в PowerPoint")};
        var save=new MenuItem{Header=T("Сохранить в библиотеку…","Зберегти до бібліотеки…")};
        menu.Items.Add(power);menu.Items.Add(save);
        var convert=MaterialChoice(menu,T("Преобразовать песню…","Перетворити пісню…"),async()=>{
            if(list.SelectedItem is not Song song)return;
            try{if(await ResolveSong(song.Path) is {} path)SongWorkbench([path]);}
            catch(OperationCanceledException){}
            catch(Exception ex){ReportError(T("Не удалось открыть песню","Не вдалося відкрити пісню"),ex);}
        });
        menu.Opened+=(_,_)=>{
            var file=(list.SelectedItem as Song)?.Path;
            var name=file!=null&&remoteSearchSongs.TryGetValue(file,out var m)?m.Name:Path.GetFileName(file);
            power.Visibility=SelectedPresentation.Supported(name,true)?Visibility.Visible:Visibility.Collapsed;
            convert.Visibility=power.Visibility;
            save.Visibility=file!=null&&(file.StartsWith("tg:",StringComparison.Ordinal)||file.StartsWith(Path.Combine(TelegramDirectory,"presentations")+Path.DirectorySeparatorChar,StringComparison.OrdinalIgnoreCase))?Visibility.Visible:Visibility.Collapsed;
        };
        async Task Run(bool libraryCopy)
        {
            if(list.SelectedItem is not Song song)return;
            try
            {
                var path=await ResolveSong(song.Path);
                if(path==null)return;
                if(libraryCopy)await SaveTelegramCopy(path,CancellationToken.None);
                else await LaunchPowerPoint(path);
            }
            catch(OperationCanceledException){}
            catch(Exception ex){ReportError(T("Не удалось открыть или сохранить файл","Не вдалося відкрити або зберегти файл"),ex);}
        }
        power.Click+=async(_,_)=>await Run(false);
        save.Click+=async(_,_)=>await Run(true);
    }
}
