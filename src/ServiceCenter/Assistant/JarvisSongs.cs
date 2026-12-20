// SPDX-License-Identifier: GPL-3.0-only
using System.IO;
using System.Text.RegularExpressions;
using ServiceCenter.Assistant;
namespace ServiceCenter;

public sealed partial class MainWindow
{
    sealed record SongChoice(string Kind,string[] Files,long Until,JarvisStep? Preview=null,bool Interrupted=false,bool Queue=false,int? Focus=null,string? Current=null,JarvisRun? Run=null);
    SongChoice? songChoice;
    void DropSongChoice()
    {
        var prior=songChoice;songChoice=null;
        prior?.Run?.Show(RunState.Cancelled);
    }
    async Task<bool> TrySongChoice(string query,CancellationToken token)
    {
        var choice=songChoice;songChoice=null;
        if(choice==null)return false;
        var answer=JarvisPlan.Selection(query,choice.Files.Length);
        if(choice.Focus is int focus&&Regex.IsMatch(query,@"(?i)^(?:(?:тогда|тоді|давай) )?(?:открой (?:е[её]|эту песню)|відкрий (?:її|цю пісню))(?:,? (?:пожалуйста|будь ласка))?[.!]?$"))
            answer=new("open","",focus);
        if(answer==null){choice.Run?.Show(RunState.Cancelled);return false;}
        if(answer.Kind=="cancel"){choice.Run?.Show(RunState.Cancelled);Bubble(T("Выбор отменён.","Вибір скасовано."));return true;}
        if(choice.Until<Environment.TickCount64||choice.Queue&&!state.SongQueue.SequenceEqual(choice.Files)||choice.Focus!=null&&choice.Current!=state.OpenSong)
        {choice.Run?.Show(RunState.Stopped);Bubble(T("Список устарел. Запросите его ещё раз.","Список застарів. Запитайте його ще раз."));return true;}
        if(answer.Number<1||answer.Number>choice.Files.Length)
        {songChoice=choice;Bubble(T("Укажите номер из списка.","Вкажіть номер зі списку."));return true;}
        var action=answer.Kind=="select"?choice.Kind:answer.Kind;
        var run=choice.Run;
        var end=RunState.Stopped;
        try
        {
            if(run!=null&&!run.Current){Bubble(T("Запросите список заново.","Запитайте список знову."));return true;}
            run?.Show(RunState.Working);
            if(!await JarvisSong(action,choice.Files[answer.Number-1],token)||action!=choice.Kind)return true;
            if(run!=null)run.Done++;
            if(choice.Preview!=null)
            {
                if(run!=null&&!run.Current)return true;
                run?.Show(RunState.Working);
                if(!await ExecuteStep([choice.Preview],0,Environment.TickCount64,token))return true;
                if(run!=null)run.Done++;
            }
            if(choice.Interrupted)Bubble(T("Остальные действия не выполнены. Дайте новую команду.","Інші дії не виконано. Дайте нову команду."));
            else end=RunState.Done;
            return true;
        }
        catch(OperationCanceledException){end=RunState.Cancelled;throw;}
        finally{run?.Show(end);}
    }
    void ShowJarvisQueue()
    {
        ChoosePlanMode(false);
        var files=state.SongQueue.ToArray();
        if(files.Length==0){Bubble(T("Очередь пуста.","Черга порожня."));return;}
        bool more=files.Length>40;
        songChoice=new("open",files,Environment.TickCount64+120000,Queue:true);
        Bubble((more?T("Первые 40 из ","Перші 40 з ")+state.SongQueue.Count+"\n":"")+
            Numbered(files.Select(Path.GetFileNameWithoutExtension))+"\n"+
            T("Для предпросмотра ответьте номером или напишите «открой вторую».","Для перегляду вкажіть номер або напишіть «відкрий другу»."));
    }
    async Task<bool> JarvisSearch(JarvisStep step,IReadOnlyList<JarvisStep> plan,int position,CancellationToken token)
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
        var mode=step.Kind=="find"?"open":step.Kind;
        var next=mode=="open"&&position+1<plan.Count&&plan[position+1].Kind=="slide"?plan[position+1]:null;
        bool interrupted=plan.Count>position+(next==null?1:2);
        songChoice=new(mode,choices,Environment.TickCount64+120000,next,interrupted);
        string intent=mode switch{
            "add"=>T("В очередь","У чергу"),"planSong"=>T("В сценарий","До сценарію"),
            _=>T("Предпросмотр","Перегляд")+(next==null?"":T(" · слайд "," · слайд ")+next.Number)};
        var card=Bubble(Sir+(step.Kind=="find"?T("какую песню открыть?","яку пісню відкрити?"):T("уточните номер песни.","уточніть номер пісні."))+
            "\n"+Numbered(choices.Select(p=>Path.GetFileNameWithoutExtension(p)+"  ·  "+Path.GetFileName(Path.GetDirectoryName(p))))+
            "\n"+intent+"\n"+T("Ответьте номером, «первую» или «отмена».","Вкажіть номер, «першу» або «скасувати».")+
            (interrupted?"\n"+T("Для остальных действий понадобится новая команда.","Для інших дій знадобиться нова команда."):""));
        card.Children.Add(Button(T("Поиск в Telegram","Пошук у Telegram"),()=>TelegramSongList(step.Arg)));
        return false;
    }
    async Task<bool> JarvisSong(string kind,string path,CancellationToken token)
    {
        if(!File.Exists(path)){Bubble(T("Файл недоступен.","Файл недоступний."));return false;}
        string title=Path.GetFileNameWithoutExtension(path);
        if(kind=="planSong")
        {
            var before=ServicePlans.Active(state)?.Steps.Count??0;
            AddToPlan([ServicePlans.FileItem(path)]);
            var active=ServicePlans.Active(state);
            if(active==null||active.Steps.Count!=before+1||active.Steps[^1].Items.FirstOrDefault()?.Source!=path)
            {Bubble(T("Проверьте новый пункт сценария.","Перевірте новий пункт сценарію."));return false;}
            Bubble(status.Text);return true;
        }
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
