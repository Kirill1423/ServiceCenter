// SPDX-License-Identifier: GPL-3.0-only
using System.IO;
using System.Text.RegularExpressions;

namespace ServiceCenter.Assistant;

internal sealed partial class JarvisBotSession
{
    internal Func<string[]>? QueueSnapshot {get;init;}
    internal Func<bool>? Paired {get;init;}
    internal Func<string>? CurrentPreview {get;init;}
    internal sealed record FollowUp(string Command,PhoneTarget? Target,long Until,long Epoch,string[] Queue,string Preview,int[]? Choices=null,bool Proposal=false,QueuePage? Remote=null)
    {
        internal bool Current(long epoch,IEnumerable<string> files,string preview)=>
            Until>=Environment.TickCount64&&Epoch==epoch&&Queue.SequenceEqual(files)&&Preview==preview;
    }
    readonly Dictionary<long,FollowUp> followUps=[];
    readonly Dictionary<long,Guid> requests=[];

    FollowUp RememberRequest(long id,string command,PhoneTarget? target,int[]? choices=null)
        =>followUps[id]=new(command,target,Environment.TickCount64+60000,LockVersion?.Invoke()??0,
            QueueSnapshot?.Invoke()??[],CurrentPreview?.Invoke()??"",choices);

    bool Current(FollowUp request)=>request.Current(LockVersion?.Invoke()??0,QueueSnapshot?.Invoke()??[],CurrentPreview?.Invoke()??"");

    async Task<bool> RemoteList(BotPerson person,string arg)
    {
        if(Control==null||!person.Has(BotRights.Queue)||arg.Length>160||arg.StartsWith("?")&&!person.Has(BotRights.Search))
        {await Tell(person.Id,Denied());return true;}
        var response=await Control(PhoneTarget.Secondary,PhoneAction.SelectionList,arg,life.Token);
        if(!Active||access.User(person.Id)!=person)return true;
        if(QueuePage.Read(response) is {} page)
        {
            var request=RememberRequest(person.Id,"/queue",PhoneTarget.Secondary,[]);
            followUps[person.Id]=request with{Remote=page};
            response=T("Трансляция","Трансляція")+" · "+page.Text+
                T("\nОтветьте «Открой вторую» или укажите номер.","\nДайте відповідь «Відкрий другу» або вкажіть номер.");
        }
        await Tell(person.Id,response);
        return true;
    }

    async Task<bool> FindInQueue(BotPerson person,string query,PhoneTarget? destination)
    {
        long id=person.Id;
        if(!person.Has(BotRights.Queue|BotRights.Search)){await Tell(id,Denied());return true;}
        if(destination==PhoneTarget.Secondary)return await RemoteList(person,"?"+query);
        if(QueueSnapshot==null)
        {
            await Tell(id,T("Для второго ПК используйте /queue и /open.","Для другого ПК використайте /queue та /open."));
            return true;
        }
        var queue=QueueSnapshot();
        int[] hits=SongCommands.Matches(queue,Telegram.PresentationFiles.Key(query+".pptx")).Take(10).ToArray();
        if(hits.Length==0){await Tell(id,T("В очереди зала совпадений нет.","У черзі зали збігів немає."));return true;}
        RememberRequest(id,"",destination??PhoneTarget.Primary,hits);
        await Tell(id,T("Очередь зала. Ответьте «Открой вторую» или укажите номер результата.",
            "Черга зали. Дайте відповідь «Відкрий другу» або вкажіть номер результату.")+"\n"+
            string.Join("\n",hits.Select((i,j)=>$"{j+1}. {Path.GetFileNameWithoutExtension(queue[i])}")));
        return true;
    }

    // Only the explicit confirmation is a new operator instruction. A model cannot call Control.
    internal static bool Suggestion(string raw,out string command,out PhoneTarget? target)
    {
        command="";target=null;
        var match=Regex.Match(raw.Trim(),@"^(here|hall|stream|both) (status|queue|show|hide|next|prev|stopbackground|(?:music|video) (?:play|stop|pause)|(?:open|slide|stanza|chorus) [1-9][0-9]{0,3})$");
        if(!match.Success)return false;
        target=match.Groups[1].Value switch{"hall"=>PhoneTarget.Primary,"stream"=>PhoneTarget.Secondary,"both"=>PhoneTarget.Both,_=>null};
        command="/"+match.Groups[2].Value;return true;
    }

    internal static string Describe(string command,bool uk)
    {
        string[] fields=command.Split(' ',2);
        var label=fields[0] switch{
            "/open"=>uk?"Відкрити пісню №":"Открыть песню №",
            "/slide"=>uk?"Показати слайд №":"Показать слайд №",
            "/stanza"=>uk?"Показати куплет №":"Показать куплет №",
            "/chorus"=>uk?"Показати приспів №":"Показать припев №",
            "/status"=>uk?"Перевірити стан":"Проверить состояние",
            "/queue"=>uk?"Показати чергу":"Показать очередь",
            "/show"=>uk?"Вивести на екран":"Вывести на экран",
            "/hide"=>uk?"Приховати показ":"Скрыть показ",
            "/next"=>uk?"Наступний слайд":"Следующий слайд",
            "/prev"=>uk?"Попередній слайд":"Предыдущий слайд",
            "/stopbackground"=>uk?"Зупинити музику та повернути тло":"Остановить музыку и вернуть фон",
            "/music"=>uk?"Музика":"Музыка",
            "/video"=>uk?"Відео":"Видео",
            _=>fields[0]};
        if(fields.Length==1)return label;
        return label+" "+(fields[1] switch{
            "play"=>uk?"· відтворити":"· воспроизвести",
            "pause"=>"· пауза","stop"=>uk?"· зупинити":"· остановить",_=>fields[1]});
    }

    internal static bool PossibleInstruction(string text)=>text.Length<=300&&!text.Contains('\n')&&!text.Contains('\r')
        &&!Regex.IsMatch(text,@"(?i)^\s*(как|як|зачем|навіщо|почему|чому|объясни|поясни|посоветуй|порадь)\b")
        &&Regex.IsMatch(text,@"(?i)\b(слайд|куплет|приспів|припев|проектор|экран|екран|песн|пісн|муз[ыи]к|видео|відео|очеред|черг|показ)\p{L}*\b")
        &&!Regex.IsMatch(text,@"(?i)\b(не|нет|ні|нельзя|ніколи|отмени|скасуй)\b");

    async Task<bool> OfferInterpretation(long id,string text,CancellationToken ct)
    {
        if(Control==null||!PossibleInstruction(text))return false;
        var key=Guid.NewGuid();requests[id]=key;
        var draft=new FollowUp("",null,Environment.TickCount64+60000,LockVersion?.Invoke()??0,
            QueueSnapshot?.Invoke()??[],CurrentPreview?.Invoke()??"");
        string raw=await ask(Interpretation(text),ct);
        if(!Active||ct.IsCancellationRequested||!requests.TryGetValue(id,out var current)||current!=key)return true;
        requests.Remove(id);
        if(!Suggestion(raw,out var command,out var target))return false;
        if(!Current(draft)){await Tell(id,T("Повторите запрос.","Повторіть запит."));return true;}
        target??=targets.TryGetValue(id,out var selected)?selected:null;
        followUps[id]=draft with{Command=command,Target=target,Proposal=true};
        await Tell(id,T("Предлагаю ","Пропоную ")+Describe(command,uk)+" · "+
            (target.HasValue?TargetName(target.Value):T("уточните ПК","уточніть ПК"))+
            T(". Для подтверждения ответьте «Выполни» либо «Отмена».",". Для підтвердження напишіть «Виконай» або «Скасувати»."));
        return true;
    }
    internal static Turn[] Interpretation(string text)
    {
        const string instruction="Определи прямую команду оператора SINAI. Если это беседа, отрицание, пример, цитата или неоднозначное действие, ответь NONE. Только одна строка: цель here (не указана), hall (зал), stream (трансляция) или both, пробел и действие: status, queue, show, hide, next, prev, stopbackground, music play|pause|stop, video play|pause|stop, open N (песня в очереди), slide N, stanza N, chorus N. Не придумывай номер. Запрещено соединять действия. queue означает только показать список. Открыть или подготовить песню по позиции означает open N без слова queue. Вопросы о дизайне, советы, просьбы объяснить и обсуждение программы всегда NONE. Примеры входа и выхода:\nКак сделать текст крупнее? => NONE\nКак добавить песню? => NONE\nПодготовь четвертую песню из очереди в зале => hall open 4\nНа двух ПК открой номер пять из списка песен => both open 5\nПерейди к слайду два на трансляции => stream slide 2\nВерни предыдущий слайд => here prev\nВыдай только ответ для последнего запроса.";
        return [new("system",instruction),new("user",text)];
    }
}
