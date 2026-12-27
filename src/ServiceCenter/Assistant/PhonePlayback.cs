// SPDX-License-Identifier: GPL-3.0-only
using System.IO;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using ServiceCenter.Assistant;

namespace ServiceCenter;

public sealed partial class MainWindow
{
    long phoneEpoch;
    CancellationTokenSource? phoneWork;
    void CancelPhoneWork(){phoneEpoch++;queueTickets.Clear();phoneWork?.Cancel();}

    async Task<string> PhoneWork(PhoneAction action,string arg,CancellationToken token)
    {
        if(closingWindow||!ServiceRunning)return TryPhone(PhoneAction.Status);
        if(action is PhoneAction.Status or PhoneAction.Lock or PhoneAction.Unlock)return TryPhone(action);
        if(state.PhoneLocked&&action is not (PhoneAction.Find or PhoneAction.Queue or PhoneAction.SelectionList))return GuardLabel;
        if(phoneWork!=null)return T("ПК занят","ПК зайнятий");
        using var job=CancellationTokenSource.CreateLinkedTokenSource(token);
        phoneWork=job;
        job.CancelAfter(action is PhoneAction.Open or PhoneAction.OpenNamed or PhoneAction.MatchedOpen or PhoneAction.SelectionOpen?19000:4000);
        var ct=job.Token;
        try
        {
            switch(action)
            {
                case PhoneAction.SelectionList:
                    return ListForChoice(arg);
                case PhoneAction.SelectionOpen:
                    if(!ResolveChoice(arg,out int selectedIndex))
                        return T("Список устарел. Обновите очередь.","Список застарів. Оновіть чергу.");
                    arg=selectedIndex.ToString();
                    goto case PhoneAction.Open;
                case PhoneAction.Queue:
                    if(state.SongQueue.Count==0)return T("Очередь пуста","Черга порожня");
                    int pages=(state.SongQueue.Count+9)/10;
                    if(!int.TryParse(arg,out int page))page=1;
                    page=Math.Clamp(page,1,pages);
                    int start=(page-1)*10;
                    return $"{page}/{pages} · /queue\n"+string.Join("\n",state.SongQueue.Skip(start).Take(10)
                        .Select((path,i)=>$"{start+i+1}. {Path.GetFileNameWithoutExtension(path)}"));
                case PhoneAction.StopBackground:
                    StopMusic();
                    return T("Музыка остановлена","Музику зупинено")+" · "+TryPhone(PhoneAction.Hide);
                case PhoneAction.Slide:
                case PhoneAction.Stanza:
                case PhoneAction.Chorus:
                    return await SongSection("/"+action.ToString().ToLowerInvariant(),arg,ct);
                case PhoneAction.MatchedOpen:
                case PhoneAction.OpenNamed:
                    bool matched=action==PhoneAction.MatchedOpen;
                    if(matched&&(arg.Length<66||arg[64]!=' '))return NoPhone;
                    string key=matched?arg[65..]:Telegram.PresentationFiles.Key(arg+".pptx");
                    var candidates=SongCommands.Matches(state.SongQueue,key,matched);
                    if(candidates.Length!=1)
                        return T("Нет однозначного совпадения. Выберите номер из /queue.","Немає однозначного збігу. Виберіть номер із /queue.");
                    int offset=candidates[0];
                    string candidate=state.SongQueue[offset];
                    if(matched&&await MatchingSong(candidate,ct)!=arg[..64])
                        return T("Тексты различаются. Выберите версии отдельно.","Тексти різняться. Виберіть версії окремо.");
                    ct.ThrowIfCancellationRequested();
                    if(state.SongQueue.ElementAtOrDefault(offset)!=candidate||state.PhoneLocked||!ServiceRunning)return NoPhone;
                    arg=(offset+1).ToString();
                    goto case PhoneAction.Open;
                case PhoneAction.Open:
                    if(!int.TryParse(arg,out int index)||index<1||index>state.SongQueue.Count)
                        return T("Укажите номер из /queue, например /open 2","Вкажіть номер із /queue, наприклад /open 2");
                    if(videoScreen!=null||video?.Playing==true)return T("Сначала остановите видео","Спершу зупиніть відео");
                    string path=state.SongQueue[index-1];
                    var previous=presenterDocument;
                    if(File.Exists(path))await LoadPresenterAsync(path,ct);
                    ct.ThrowIfCancellationRequested();
                    return presenterDocument!=null&&previous!=presenterDocument&&state.OpenSong==path?
                        (action==PhoneAction.MatchedOpen?"matched:":"")+T("Предпросмотр · ","Перегляд · ")+Path.GetFileNameWithoutExtension(path):T("Песня не открыта","Пісню не відкрито");
                case PhoneAction.Find:
                case PhoneAction.Verse:
                    if(state.BiblePrimary is not {} id||arg.Length==0)return T("Выберите перевод и укажите стих","Виберіть переклад і вкажіть вірш");
                    var hint=await Task.Run(()=>VerseHints.Find(bible,id,arg,ct),ct);
                    ct.ThrowIfCancellationRequested();
                    if(action==PhoneAction.Find)
                    {
                        if(hint!=null)return hint.Reference+" · "+hint.Verse.Text;
                        var found=await Task.Run(()=>bible.Search(id,arg,false,0,ct),ct);
                        ct.ThrowIfCancellationRequested();
                        return found.Total==0?T("Ничего не найдено","Нічого не знайдено"):
                            string.Join("\n",MakeBibleRows(found.Rows.Take(4)).Select(x=>x.Reference+" · "+x.Verse.Text));
                    }
                    if(hint==null||state.BiblePrimary!=id)return T("Проверьте ссылку · /verse Ін 3:16","Перевірте посилання · /verse Ін 3:16");
                    if(videoScreen!=null)return T("Сначала скройте видео","Спочатку сховайте відео");
                    PreviewHint(hint);
                    return CurrentPresentedBibleVerse() is {} verse&&verse.Book==hint.Verse.Book&&verse.Number==hint.Verse.Number&&
                        verse.Chapter==hint.Verse.Chapter&&verse.Text==hint.Verse.Text&&state.BiblePreviewActive?
                        hint.Reference+" · "+TryPhone(PhoneAction.Show):T("Показ отменён","Показ скасовано");
                case PhoneAction.Music:
                    if(CurrentMusicPath==null)return T("Выберите трек на ПК","Виберіть трек на ПК");
                    switch(arg)
                    {
                        case "play":
                            if(video?.Playing==true)return T("Сначала остановите видео","Спершу зупиніть відео");
                            PlayMusic();break;
                        case "pause":PauseMusic();break;
                        case "stop":StopMusic();break;
                        default:return "/music play · /music pause · /music stop";
                    }
                    return T("Команда плееру · ","Команда плеєру · ")+arg;
                case PhoneAction.Video:
                    if(video is not {Ready:true})return T("Выберите видео на ПК","Виберіть відео на ПК");
                    switch(arg)
                    {
                        case "play":if(!video.Playing)ToggleVideo();break;
                        case "pause":if(video.Playing)ToggleVideo();break;
                        case "stop":StopVideo();break;
                        case "show":ShowVideo();return OutputLabel();
                        default:return "/video play · /video pause · /video stop · /video show";
                    }
                    return T("Команда видеоплееру · ","Команда відеоплеєру · ")+arg;
                case PhoneAction.Shot:
                    if(videoScreen!=null||output?.LivePng() is not {} png)
                        return T("На выходе нет слайда. Снимок доступен для презентации и Библии.","На виході немає слайда. Знімок доступний для презентації та Біблії.");
                    return await Task.Run(()=>PhoneJpeg(png),ct);
                default:return TryPhone(action);
            }
        }
        catch(OperationCanceledException){return T("Действие отменено","Дію скасовано");}
        catch(Exception){return T("Не удалось выполнить команду","Не вдалося виконати команду");}
        finally{phoneWork=null;}
    }

    // Only the encoded slide from the output controller, never a screen or window capture.
    internal static string PhoneJpeg(byte[] png)
    {
        using var input=new MemoryStream(png);
        var source=BitmapFrame.Create(input,BitmapCreateOptions.None,BitmapCacheOption.OnLoad);
        for(int width=1280;width>=160;width/=2)
        {
            double scale=Math.Min(1d,(double)width/source.PixelWidth);
            var encoder=new JpegBitmapEncoder{QualityLevel=78};
            encoder.Frames.Add(BitmapFrame.Create(new TransformedBitmap(source,new ScaleTransform(scale,scale))));
            using var bytes=new MemoryStream();encoder.Save(bytes);
            if(bytes.Length<=48000)return "jpeg:"+Convert.ToBase64String(bytes.ToArray());
        }
        throw new InvalidDataException();
    }
}
