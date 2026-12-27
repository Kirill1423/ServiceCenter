// SPDX-License-Identifier: GPL-3.0-only
namespace ServiceCenter.Assistant;

internal enum PhoneTarget { Primary, Secondary, Both }
internal enum PhoneAction { Status, Show, Hide, Next, Previous, Lock, Unlock, Queue, Open, Verse, Find, Music, Video, Shot, MatchedOpen, Stanza, Chorus, Slide, StopBackground, OpenNamed, SelectionList, SelectionOpen }

internal sealed partial class JarvisBotSession
{
    readonly Dictionary<long,PhoneTarget> targets=[];
    internal Func<PhoneTarget,PhoneAction,string,CancellationToken,Task<string>>? Control {get;init;}
    string TargetName(PhoneTarget target)=>target switch{
        PhoneTarget.Secondary=>T("Второй ПК","Другий ПК"),
        PhoneTarget.Both=>T("Оба ПК","Обидва ПК"),
        _=>T("Основной ПК","Основний ПК")};
    string Controls(BotPerson p)=>T("/pc 1 — основной · /pc 2 — второй · /pc both — оба",
        "/pc 1 — основний · /pc 2 — другий · /pc both — обидва")+
        (p.Has(BotRights.Projector)?T("\n/show — показать · /hide — скрыть\n/next — далее · /prev — назад",
        "\n/show — показати · /hide — сховати\n/next — далі · /prev — назад"):"")+
        (p.Has(BotRights.Queue)?"\n/queue 1":"")+(p.Has(BotRights.Search)?"\n/find "+T("текст или ссылка","текст або посилання"):"")+
        (p.Has(BotRights.Projector)?"\n/open 2":"")+(p.Has(BotRights.Verse|BotRights.Projector)?"\n/verse Ін 3:16":"")+(p.Has(BotRights.Shot)?"\n/shot":"")+
        (p.Has(BotRights.Media)?"\n/music play|pause|stop":"")+(p.Has(BotRights.Video)?"\n/video play|pause|stop"+(p.Has(BotRights.Projector)?"|show":""):"")+
        (p.Admin?T("\n/lock — запретить управление · /unlock — разрешить","\n/lock — заборонити керування · /unlock — дозволити"):"")+
        (p.Has(BotRights.Projector)?T("\nМожно написать «На втором ПК покажи следующий слайд». Выбор ПК действует на одну команду.",
            "\nМожна написати «На другому ПК покажи наступний слайд». Вибір ПК діє на одну команду."):"");
    async Task<bool> PhoneText(BotPerson person,string text,long age)
    {
        if(Control==null)return false;
        var id=person.Id;
        var phrase=PhonePhrases.Parse(text);
        string? remoteChoice=null;
        string reply=text.ToLowerInvariant().TrimEnd('.','!');
        bool confirmation=reply is "выполни" or "виконай";
        if(followUps.Remove(id,out var pending))
        {
            if(reply is "отмена" or "скасувати" or "отмени" or "скасуй")
            {await Tell(id,T("Отменено.","Скасовано."));return true;}
            PhoneTarget? dest=PhonePhrases.Destination(text);
            int choice=QueuePage.Choice(reply);
            bool choosing=pending.Choices!=null&&(phrase?.Command.StartsWith("/open ")==true||choice>0);
            if(choosing||confirmation||dest!=null)
            {
                if(!Current(pending)||age is < -2 or > 5)
                {await Tell(id,T("Выбор устарел. Повторите запрос.","Вибір застарів. Повторіть запит."));return true;}
                if(pending.Proposal&&!confirmation)
                {
                    followUps[id]=pending with{Target=dest};
                    await Tell(id,TargetName(dest!.Value)+" · "+Describe(pending.Command,uk)+T(" — ответьте «Выполни»."," — дайте відповідь «Виконай»."));
                    return true;
                }
                if(choosing&&pending.Remote is {} page)
                {
                    int n=choice>0?choice:PhonePhrases.Position(phrase!.Value.Command[6..]);
                    remoteChoice=page.Select(n);
                    if(remoteChoice.Length==0||phrase?.Target is PhoneTarget.Primary or PhoneTarget.Both)
                    {await Tell(id,T("Выберите номер из списка трансляции.","Виберіть номер зі списку трансляції."));return true;}
                    phrase=("/open "+n,PhoneTarget.Secondary);
                }
                else if(choosing)
                {
                    if(phrase?.Target==PhoneTarget.Secondary)
                    {await Tell(id,T("Это список зала. Запросите очередь второго ПК.","Це список зали. Запитайте чергу другого ПК."));return true;}
                    int n=choice>0?choice:PhonePhrases.Position(phrase!.Value.Command[6..]);
                    if(pending.Command=="/queue"&&n>10&&pending.Choices!.Contains(n-1))n=Array.IndexOf(pending.Choices!,n-1)+1;
                    if(n<1||n>pending.Choices!.Length){await Tell(id,T("Нет такого варианта.","Немає такого варіанта."));return true;}
                    phrase=("/open "+(pending.Choices[n-1]+1),phrase?.Target??pending.Target);
                }
                else if(pending.Choices==null&&(confirmation||pending.Target==null))
                    phrase=(pending.Command,pending.Target??dest);
                else return false;
            }
        }
        if(phrase.HasValue)text=phrase.Value.Command;
        if(text.StartsWith("/songs ",StringComparison.Ordinal))
            return await FindInQueue(person,text[7..],phrase?.Target??targets.GetValueOrDefault(id));
        var key=text.ToLowerInvariant();
        if(key=="/pc"||key.StartsWith("/pc "))
        {
            if(age is < -2 or > 5)await Tell(id,T("Повторите выбор ПК.","Повторіть вибір ПК."));
            else
            {
                PhoneTarget? choice=key switch{"/pc 1"=>PhoneTarget.Primary,"/pc 2"=>PhoneTarget.Secondary,"/pc both"=>PhoneTarget.Both,_=>null};
                if(choice.HasValue){targets[id]=choice.Value;Audit(id,"pc","selected",choice.Value);}
                await Tell(id,TargetName(targets.GetValueOrDefault(id))+"\n"+Controls(person));
            }
            return true;
        }
        int split=key.IndexOf(' ');
        string arg=split<0?"":text[(split+1)..].Trim();
        PhoneAction? action=key.Split(' ')[0] switch{
            "/stanza"=>PhoneAction.Stanza,"/chorus"=>PhoneAction.Chorus,"/slide"=>PhoneAction.Slide,
            "/stopbackground" when split<0=>PhoneAction.StopBackground,"/song"=>PhoneAction.OpenNamed,
            "/queue"=>PhoneAction.Queue,"/open"=>PhoneAction.Open,"/find"=>PhoneAction.Find,
            "/verse"=>PhoneAction.Verse,"/music"=>PhoneAction.Music,"/video"=>PhoneAction.Video,"/shot"=>PhoneAction.Shot,
            _=>key switch{
            "/status" or "состояние" or "стан"=>PhoneAction.Status,
            "/show" or "на экран" or "на екран"=>PhoneAction.Show,
            "/hide" or "скрыть слайд" or "сховати слайд"=>PhoneAction.Hide,
            "/next" or "следующий слайд" or "наступний слайд"=>PhoneAction.Next,
            "/prev" or "предыдущий слайд" or "попередній слайд"=>PhoneAction.Previous,
            "/lock"=>PhoneAction.Lock,"/unlock"=>PhoneAction.Unlock,_=>null}};
        if(action==null)return false;
        if(action==PhoneAction.Queue&&arg!=""&&(!int.TryParse(arg,out int pageNumber)||pageNumber<1))
        {await Tell(id,Controls(person));return true;}
        bool allowed=action switch{
            PhoneAction.StopBackground=>person.Has(BotRights.Media|BotRights.Projector),
            PhoneAction.OpenNamed=>person.Has(BotRights.Search|BotRights.Projector),
            PhoneAction.Status=>person.Has(BotRights.Status),
            PhoneAction.Queue=>person.Has(BotRights.Queue),
            PhoneAction.Find=>person.Has(BotRights.Search),
            PhoneAction.Verse=>person.Has(BotRights.Verse|BotRights.Projector),
            PhoneAction.Shot=>person.Has(BotRights.Shot),
            PhoneAction.Music=>person.Has(BotRights.Media),
            PhoneAction.Video=>person.Has(BotRights.Video)&&(arg!="show"||person.Has(BotRights.Projector)),
            PhoneAction.Lock or PhoneAction.Unlock=>person.Admin,
            _=>person.Has(BotRights.Projector)};
        bool stale=action is not (PhoneAction.Status or PhoneAction.Find or PhoneAction.Queue)&&(age is < -2 or > 5);
        if(allowed&&!stale&&arg.Length<=160&&phrase.HasValue&&phrase.Value.Target==null&&
            !targets.ContainsKey(id)&&Paired?.Invoke()==true)
        {
            RememberRequest(id,text,null);
            await Tell(id,T("Где выполнить команду? Зал, трансляция или оба ПК?",
                "Де виконати команду? Зал, трансляція чи обидва ПК?"));
            return true;
        }
        var target=phrase?.Target??targets.GetValueOrDefault(id);
        Audit(id,action.Value.ToString(),!allowed?"denied":arg.Length>160?"invalid":stale?"expired":"requested",target);
        if(!allowed)await Tell(id,Denied());
        else if(arg.Length>160)await Tell(id,Controls(person));
        else if(stale)
            await Tell(id,T("Команда устарела. Повторите её.","Команда застаріла. Повторіть її."));
        else
        {
            if(action==PhoneAction.Queue&&target==PhoneTarget.Secondary)
                return await RemoteList(person,arg);
            var answer=remoteChoice==null?await Control(target,action.Value,arg,life.Token):
                await Control(target,PhoneAction.SelectionOpen,remoteChoice,life.Token);
            if(!Active||access.User(id)!=person)return true;
            if(action==PhoneAction.Queue&&target==PhoneTarget.Primary&&QueueSnapshot!=null&&answer.Contains(" · /queue\n"))
            {
                int page=int.TryParse(arg,out int n)?Math.Max(1,n):1;
                int size=QueueSnapshot().Length;
                if(size>0)
                {
                    int start=Math.Min(page-1,(size-1)/10)*10;
                    RememberRequest(id,"/queue",target,Enumerable.Range(start,Math.Min(10,size-start)).ToArray());
                }
            }
            if(action!=PhoneAction.Shot)await Tell(id,answer);
            else foreach(var part in answer.Split("\n\n"))
            {
                if(!Active||access.User(id)!=person)break;
                int offset=part.IndexOf("jpeg:",StringComparison.Ordinal);
                if(offset<0){await Tell(id,part);continue;}
                try{await api.SendOutput(id,part[..offset].TrimEnd(' ','·'),Convert.FromBase64String(part[(offset+5)..]),life.Token);}
                catch(Exception)when(Active){await Tell(id,T("Не удалось отправить кадр.","Не вдалося надіслати кадр."));}
            }
        }
        return true;
    }
}
