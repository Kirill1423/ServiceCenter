// SPDX-License-Identifier: GPL-3.0-only
using System.IO;
using System.Text.RegularExpressions;
using ServiceCenter.Assistant;
namespace ServiceCenter;

public sealed partial class MainWindow
{
    sealed record SongChoice(string Kind,string[] Files,long Until);
    SongChoice? songChoice;
    async Task<bool> TrySongChoice(string query,CancellationToken token)
    {
        var choice=songChoice;songChoice=null;
        if(choice==null||choice.Until<Environment.TickCount64||!int.TryParse(query,out int number))return false;
        if(number<1||number>choice.Files.Length){songChoice=choice;Bubble(T("Укажите номер из списка.","Вкажіть номер зі списку."));return true;}
        await JarvisSong(choice.Kind,choice.Files[number-1],token);return true;
    }
    async Task<bool> JarvisSearch(JarvisStep step,CancellationToken token)
    {
        if(string.IsNullOrWhiteSpace(step.Arg)){Bubble(T("Уточните название.","Уточніть назву."));return false;}
        var paths=state.SongQueue.ToArray();
        var found=await Task.Run(()=>library.Search(step.Arg,token),token);
        token.ThrowIfCancellationRequested();
        var title=LibraryService.Normalize(step.Arg);
        var files=paths.Where(p=>LibraryService.Normalize(Path.GetFileNameWithoutExtension(p)).Contains(title))
            .Concat(found.Where(s=>!s.Deleted&&!s.Missing).Select(s=>s.Path))
            .Distinct(StringComparer.OrdinalIgnoreCase).Where(File.Exists).ToArray();
        var exact=files.Where(p=>LibraryService.Normalize(Path.GetFileNameWithoutExtension(p))==title).ToArray();
        if(exact.Length==1&&step.Kind!="find")return await JarvisSong(step.Kind,exact[0],token);
        if(files.Length==0)
        {
            Bubble(Sir+T("в библиотеке совпадений нет.","у бібліотеці збігів немає."))
                .Children.Add(Button(T("Искать по выбранным чатам","Шукати у вибраних чатах"),()=>TelegramSongList(step.Arg)));
            return false;
        }
        var choices=files.Take(8).ToArray();
        contactChoice=null;
        songChoice=new(step.Kind=="find"?"open":step.Kind,choices,Environment.TickCount64+120000);
        var card=Bubble(Sir+(step.Kind=="find"?T("какую песню открыть?","яку пісню відкрити?"):T("уточните номер песни.","уточніть номер пісні."))+
            "\n"+Numbered(choices.Select(p=>Path.GetFileNameWithoutExtension(p)+"  ·  "+Path.GetFileName(Path.GetDirectoryName(p)))));
        card.Children.Add(Button(T("Поиск в Telegram","Пошук у Telegram"),()=>TelegramSongList(step.Arg)));
        return false;
    }
    async Task<bool> JarvisSong(string kind,string path,CancellationToken token)
    {
        if(!File.Exists(path)){Bubble(T("Файл недоступен.","Файл недоступний."));return false;}
        string title=Path.GetFileNameWithoutExtension(path);
        if(kind=="planSong"){AddToPlan([ServicePlans.FileItem(path)]);Bubble(status.Text);return true;}
        if(kind=="add")
        {
            bool exists=state.SongQueue.Contains(path,StringComparer.OrdinalIgnoreCase);
            if(!exists){state.SongQueue.Add(path);RefreshQueue();Persist();}
            Bubble((exists?T("Уже в очереди","Уже в черзі"):T("Добавлено в очередь","Додано до черги"))+" · "+title);
            return true;
        }
        if(videoScreen!=null||video?.Playing==true){Bubble(T("Сначала остановите видео.","Спершу зупиніть відео."));return false;}
        var old=presenterDocument;
        await LoadPresenterAsync(path,token);token.ThrowIfCancellationRequested();
        if(ReferenceEquals(old,presenterDocument)||state.OpenSong!=path||presenterDocument==null)
        {Bubble(T("Открытие прервано. Следующие действия отменены.","Відкриття перервано. Наступні дії скасовано."));return false;}
        Bubble(T("Открыл в предпросмотре · ","Відкрив у перегляді · ")+title);return true;
    }

    internal async Task JarvisCreate(string command,CancellationToken token,string? lyrics=null)
    {
        var parts=command.Split('\n',2);string heading=parts[0].Trim();
        string body=lyrics??parts.ElementAtOrDefault(1)?.Trim()??"";
        var title=Regex.Match(heading,"[«\"]([^»\"]+)[»\"]").Groups[1].Value;
        string? original=null;
        if(body==""&&state.OpenSong!=null&&File.Exists(state.OpenSong)&&!state.BiblePreviewActive)
            original=state.OpenSong;
        if(body==""&&original==null)
        {
            Bubble(Sir+T("укажите название в кавычках и текст со следующей строки, либо откройте исходную песню.","вкажіть назву в лапках і текст із наступного рядка або відкрийте пісню."));return;
        }
        if(title=="")title=original!=null?Path.GetFileNameWithoutExtension(original):body.Split('\n')[0];
        title=SongBatch.SafeName(title);
        bool both=Regex.IsMatch(heading,@"(?i)\b(две|дві|обе|обидві|2)\b|зал\w* и хромак|зал\w* і хромак");
        bool chroma=Regex.IsMatch(heading,"(?i)хромак");
        var styles=state.SongTemplates.Where(x=>(both||x.Key==chroma)&&x.Id==(x.Key?state.KeyTemplate:state.HallTemplate)).ToArray();
        if(styles.Length!=(both?2:1))throw new InvalidDataException(T("Проверьте шаблоны песен.","Перевірте шаблони пісень."));
        string destination=SongDestination;
        var request=new SongInput(title,original,original==null?body:null);
        if(!AppDialogs.Confirm(this,T("Создать презентации?","Створити презентації?"),
            title+"\n"+string.Join(" · ",styles.Select(x=>x.Name))+"\n"+destination+"\n"+(original??body[..Math.Min(body.Length,240)]),()=>{},state.Language=="uk"))return;
        var result=await Task.Run(()=>SongBatch.Run([request],styles,destination,null,token),token);
        token.ThrowIfCancellationRequested();
        foreach(var row in result)
        {
            if(row.File==null){Bubble(row.Error??T("Файл не создан.","Файл не створено."));continue;}
            var card=Bubble(T("Создано · ","Створено · ")+row.Template+"\n"+Path.GetFileName(row.File)+" · "+row.Count);
            card.Children.Add(Button(T("В предпросмотр","До перегляду"),()=>OpenPresenter(row.File)));
            card.Children.Add(Button(T("Добавить в очередь","Додати до черги"),()=>AssistantAction(ct=>JarvisSong("add",row.File,ct))));
        }
    }
}
