// SPDX-License-Identifier: GPL-3.0-only
using System.Text.RegularExpressions;

namespace ServiceCenter.Assistant;

internal sealed class DraftError(string message):Exception(message);
internal sealed record BotTarget(string Title,long Id,Func<Action<string>,CancellationToken,Task<string>> Run);
internal sealed record BotDraft(string Message,BotTarget[] Targets,bool Follow);

internal sealed partial class JarvisBotSession
{
    internal Func<string,CancellationToken,Task<BotDraft>>? Prepare {get;init;}
    internal Func<string,CancellationToken,Task<bool>>? Remember {get;init;}
    sealed record Offer(string Key,BotDraft Draft,long Until);
    sealed class Assignment(BotPerson owner,string message,string name,long chat,CancellationTokenSource stop)
    {
        public readonly string Key=Guid.NewGuid().ToString("N");
        public readonly BotPerson Owner=owner;
        public readonly string Name=name; public readonly long Chat=chat;
        public readonly string Message=message;
        public readonly DateTimeOffset At=DateTimeOffset.Now;
        public CancellationTokenSource? Stop=stop;
        public string State="",Report="";
    }
    readonly Dictionary<long,Offer> offers=[];
    readonly List<Assignment> assignments=[];
    static string SingleLine(string s)=>Regex.Replace(s,@"[\s\p{Cf}\p{Cc}]+"," ").Trim();
    static string Short(string s,int limit=55)=>s.Length>limit?s[..limit]+"…":s;
    static object Key(string label,string data)=>new{text=label,callback_data=data};
    bool MaySend(long id)=>Active&&access.User(id) is {} p&&p.Has(BotRights.Send|BotRights.Chat);
    internal Action<string,string>? TrackDesktop(string name,long chat,string text,CancellationTokenSource lifetime)
    {
        if(!Active||!Ready)return null;
        var desktop=new BotPerson(0,T("Оператор ПК","Оператор ПК"));
        var task=new Assignment(desktop,text,name,chat,lifetime)
            {State=T("Жду ответа","Очікую відповідь")};
        Audit(0,"task","requested");Keep(task);
        return (label,report)=>{
            task.Stop=null;task.State=label;
            if(report.Length>0)task.Report=report;
            Audit(0,"task","finished");SharedAssignment(task);
        };
    }
    void Keep(Assignment item)
    {
        assignments.Add(item);
        if(assignments.Count>40)assignments.Remove(assignments.First(x=>x.Stop==null));
    }
    void DropOffers()
    {
        foreach(var id in offers.Where(x=>x.Value.Until<=Environment.TickCount64).Select(x=>x.Key).ToArray())offers.Remove(id);
    }
    void Invalidate(long id)
    {
        offers.Remove(id);
        foreach(var task in assignments.Where(x=>x.Owner.Id==id).ToArray())task.Stop?.Cancel();
    }
    async Task<bool> AssignmentText(BotPerson p,string input)
    {
        var id=p.Id;
        var text=Regex.Replace(input,@"(?i)^(?:(?:джарвис|джарвіс|jarvis)[,!\s]+)?(?:(?:пожалуйста|будь ласка)[,\s]+)?","").Trim();
        DropOffers();
        if(Regex.IsMatch(text,@"(?i)^(?:/tasks|поручения|доручення|(?:покажи )?(?:все |всі |активные |активні )?(?:поручения|доручення|задачи|завдання)|чем ты сейчас занят|чим ти зараз зайнятий|чем ты сейчас занимаешься|какие (?:задачи|поручения)(?: сейчас)?(?: выполняются| активны| ещё не выполнены)?|які (?:завдання|доручення)(?: зараз)?(?: активні| виконуються)?)[?.!]*$"))
        {
            Audit(id,"tasks",MaySend(id)?"requested":"denied");if(!MaySend(id))await Tell(id,Denied());else await Board(id);
            return true;
        }
        if(text is "/cancel" or "Отмена" or "отмена" or "Скасувати" or "скасувати")
        {
            if(offers.Remove(id))await Tell(id,T("Черновик отменён.","Чернетку скасовано."));
            else if(MaySend(id))await Board(id);
            else await Tell(id,Denied());
            return true;
        }
        if(MaySend(id)&&Regex.IsMatch(text,@"(?i)^(?:какие (?:сегодня |завтра )?(?:будут )?песни|які (?:сьогодні |завтра )?(?:будуть )?пісні|(?:где|де|покажи) (?:список|перелік) (?:песен|пісень))\b"))
        {
            var day=DelegationReply.Day(text,uk)??(uk?"сьогодні":"сегодня");
            var related=assignments.LastOrDefault(x=>DelegationReply.SongRequest(x.Message)&&DelegationReply.Day(x.Message,uk)==day);
            if(related!=null)await Detail(id,related);
            else await Tell(id,T("В этом сеансе не нашёл поручения на этот день. Пример запроса — «Узнай у Богдана список песен на сегодня».",
                "У цьому сеансі немає доручення на цей день. Приклад запиту — «Дізнайся у Богдана список пісень на сьогодні»."));
            return true;
        }
        if(text=="/memory")
        {
            Audit(id,"memory",p.Has(BotRights.Chat)?"requested":"denied");
            if(!p.Has(BotRights.Chat))await Tell(id,Denied());
            else await Tell(id,T("Общие заметки","Спільні нотатки")+"\n"+facts());
            return true;
        }
        var note=Regex.Match(text,@"(?i)^(?:запомни|запам[’'ʼ]?ятай|/remember)[ ,:]+(.+)$");
        if(note.Success)
        {
            if(!p.Admin||Remember==null){Audit(id,"remember","denied");await Tell(id,Denied());return true;}
            bool saved=false;
            try{saved=await Remember(note.Groups[1].Value.Trim(),life.Token);}catch{}
            Audit(id,"remember",saved?"saved":"failed");await Tell(id,saved?T("Добавлено в общие заметки.","Додано до спільних нотаток."):
                T("Запись не сохранена. Проверьте память на ПК.","Запис не збережено. Перевірте пам’ять на ПК."));
            return true;
        }
        if(!Regex.IsMatch(text,@"(?i)^(?:попроси(?:те|ть)?|попросіть|узнай(?:те)?|дізнайся|спитай(?:те)?|уточни(?:те)?|запитай(?:те)?|спроси(?:те)?|напиши(?:те)?|отправь|надішли)\s"))return false;
        Audit(id,"draft",MaySend(id)?"requested":"denied");if(!MaySend(id)||Prepare==null){await Tell(id,Denied());return true;}
        if(jobs.ContainsKey(id)||jobs.Count>=3){await Tell(id,T("Дождитесь ответа и повторите.","Зачекайте на відповідь і повторіть."));return true;}
        offers.Remove(id);
        _=PrepareOffer(id,text);
        return true;
    }
    async Task PrepareOffer(long id,string input)
    {
        using var task=CancellationTokenSource.CreateLinkedTokenSource(life.Token);
        jobs[id]=task;task.CancelAfter(TimeSpan.FromMinutes(3));
        try
        {
            var draft=await Prepare!(input,task.Token);
            task.Token.ThrowIfCancellationRequested();
            if(!MaySend(id))return;
            var offer=new Offer(Guid.NewGuid().ToString("N"),draft,Environment.TickCount64+120000);
            offers[id]=offer;
            var keys=draft.Targets.Select((target,n)=>new[]{Key(T("Отправить · ","Надіслати · ")+
                Short(SingleLine(target.Title),30)+" · "+target.Id,$"send:{offer.Key}:{n}")}).ToList();
            keys.Add([Key(T("Отмена","Скасувати"),"discard:"+offer.Key)]);
            string info=T("Черновик · с аккаунта Unigram. Выберите адресата за 2 минуты.",
                "Чернетка · з облікового запису Unigram. Виберіть одержувача за 2 хвилини.")+
                (draft.Follow?T("\nВозможны два уточнения.","\nМожливі два уточнення."):"")+
                T("\nПоручение и итог видны операторам с правом переписки.","\nДоручення й підсумок доступні операторам з правом листування.");
            await Tell(id,info+"\n\n"+draft.Message,new{inline_keyboard=keys});
        }
        catch(Exception e)
        {
            if(MaySend(id)&&!task.IsCancellationRequested)await Tell(id,e is DraftError?e.Message:T(
                "Не удалось подготовить сообщение. Проверьте Unigram и модель.","Не вдалося підготувати повідомлення. Перевірте Unigram і модель."));
        }
        finally{jobs.Remove(id);}
    }
    string Caption(Assignment a)=>$"{a.At:HH:mm} · {Short(SingleLine(a.Owner.Name),32)} → {Short(SingleLine(a.Name),32)}";
    async Task Board(long id)
    {
        if(assignments.Count==0){await Tell(id,T("В этом сеансе поручений нет.","У цьому сеансі доручень немає."));return;}
        var rows=assignments.OrderByDescending(a=>a.Stop!=null).ThenByDescending(a=>a.At).Take(20).ToArray();
        var keys=rows.Select((a,n)=>new[]{Key($"{n+1} · {Short(SingleLine(a.Name),30)}","view:"+a.Key)}).ToArray();
        await Tell(id,T("Поручения · последние 20","Доручення · останні 20")+"\n"+
            string.Join("\n",rows.Select((a,n)=>$"{n+1}. {Caption(a)} · {a.State}")),new{inline_keyboard=keys});
    }
    Task Detail(long id,Assignment a)=>Tell(id,Caption(a)+"\n"+a.State+"\n\n"+a.Message+
        (a.Report==""?"":"\n\n"+a.Report),a.Stop==null?null:
        new{inline_keyboard=new[]{new[]{Key(T("Прекратить ожидание","Припинити очікування"),"stop:"+a.Key)}}});
    string AssignmentClick(long id,string data)
    {
        DropOffers();
        string stale=T("Кнопка устарела или нет доступа","Кнопка застаріла або немає доступу");
        if(!MaySend(id))return stale;
        var parts=data.Split(':');
        if(parts.Length<2)return stale;
        if(parts[0] is "send" or "discard")
        {
            if(!offers.TryGetValue(id,out var offer)||offer.Key!=parts[1])return stale;
            if(parts[0]=="discard"){offers.Remove(id);return T("Отменено","Скасовано");}
            if(parts.Length!=3||!int.TryParse(parts[2],out int n)||n<0||n>=offer.Draft.Targets.Length)return stale;
            var target=offer.Draft.Targets[n];
            if(assignments.Any(a=>a.Stop!=null&&a.Chat==target.Id))
                return T("В этом чате уже ждут ответ","У цьому чаті вже чекають відповідь");
            offers.Remove(id);
            var a=new Assignment(access.User(id)!,offer.Draft.Message,target.Title,target.Id,CancellationTokenSource.CreateLinkedTokenSource(life.Token));
            Audit(id,"task","requested");Keep(a);
            _=Execute(a,target);
            return T("Поручение принято","Доручення прийнято");
        }
        var item=assignments.Find(x=>x.Key==parts[1]);
        if(item==null)return stale;
        if(parts[0]=="view"){Audit(id,"detail","requested");_=Detail(id,item);return T("Подробности в чате","Подробиці в чаті");}
        if(parts[0]!="stop"||item.Stop==null||item.Stop.IsCancellationRequested)return stale;
        item.Report=T("Остановил оператор · ","Зупинив оператор · ")+SingleLine(access.User(id)!.Name);
        Audit(id,"task","stopped");item.Stop.Cancel();
        return T("Останавливаю. Отправленные сообщения остаются в чате.","Зупиняю. Надіслані повідомлення залишаться в чаті.");
    }
    async Task Execute(Assignment a,BotTarget target)
    {
        using var cts=a.Stop!;
        cts.CancelAfter(TimeSpan.FromHours(1));
        a.State=T("Отправляю","Надсилаю");
        try
        {
            bool notified=false;
            var report=await target.Run(stage=>{
                if(cts.IsCancellationRequested)return;
                a.State=stage switch{
                    "sent"=>T("Жду ответа","Очікую відповідь"),
                    "clarify"=>T("Уточняю","Уточнюю"),
                    "waiting" or "collecting"=>T("Собираю ответ","Збираю відповідь"),
                    _=>a.State};
                if(stage=="sent"&&!notified&&access.Subscribed(a.Owner.Id,BotAlerts.Progress)&&MaySend(a.Owner.Id)){notified=true;_=Detail(a.Owner.Id,a);}
            },cts.Token);
            cts.Token.ThrowIfCancellationRequested();
            Audit(a.Owner.Id,"task","finished");a.Report=report;a.State=T("Ответ получен","Відповідь отримано");
        }
        catch(OperationCanceledException)
        {
            Audit(a.Owner.Id,"task","stopped");a.State=T("Ожидание завершено","Очікування завершено");
            if(a.Report=="")a.Report=T("Остановлено или истёк час ожидания.","Зупинено або минула година очікування.");
        }
        catch(Exception e)
        {
            Audit(a.Owner.Id,"task","failed");a.State=T("Проверьте чат","Перевірте чат");
            a.Report=e is DraftError?e.Message:T("Переписка прервана. Проверьте Unigram перед повтором.","Листування перервано. Перевірте Unigram перед повторенням.");
        }
        finally{a.Stop=null;}
        if(MaySend(a.Owner.Id)&&access.Subscribed(a.Owner.Id,BotAlerts.Results))await Detail(a.Owner.Id,a);
        SharedAssignment(a);
    }
}
