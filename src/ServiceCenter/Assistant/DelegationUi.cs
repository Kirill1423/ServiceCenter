// SPDX-License-Identifier: GPL-3.0-only
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Windows.Controls;
using ServiceCenter.Assistant;
using ServiceCenter.Telegram;
using ServiceCenter.Telegram.Unigram;

namespace ServiceCenter;

public sealed partial class MainWindow
{
    internal Func<string,object,CancellationToken,Task<JsonElement>>? TestJarvisTelegram {get;set;}
    internal int JarvisPollMs {get;set;}=2500;
    sealed record ChatRun(long Chat,string Name,CancellationTokenSource Lifetime);
    sealed record ContactChoice(AssistantContact[] Contacts,string Text,string Request,bool History,long Until,AssistantTasks Tasks,bool Automatic);
    readonly Dictionary<long,ChatRun> conversations=[];
    ContactChoice? contactChoice;
    void StopDelegation()
    {
        contactChoice=null;
        foreach(var task in conversations.Values.ToArray())task.Lifetime.Cancel();
    }
    void CancelChat(long id){if(conversations.TryGetValue(id,out var current))current.Lifetime.Cancel();}

    async Task<bool> TryContactChoice(string query,CancellationToken token)
    {
        if(contactChoice is not {} pending)return false;
        contactChoice=null;
        if(query.Equals("отмена",StringComparison.OrdinalIgnoreCase)||query.Equals("скасувати",StringComparison.OrdinalIgnoreCase))
        {Bubble(T("Отменено.","Скасовано."));return true;}
        if(!int.TryParse(query,out int n))return false;
        if(pending.Until<Environment.TickCount64){Bubble(T("Выберите чат заново.","Оберіть чат знову."));return true;}
        if(n<1||n>pending.Contacts.Length){contactChoice=pending;Bubble(T("Укажите номер из списка.","Вкажіть номер зі списку."));return true;}
        await UseContact(pending,pending.Contacts[n-1],token);return true;
    }
    async Task<ContactChoice> PrepareRequest(string input,CancellationToken token)
    {
        var client=unigramProcess?.Commands;
        if(client==null&&TestJarvisTelegram==null)throw new DraftError(Sir+T("сначала войдите в Telegram.","спершу увійдіть у Telegram."));
        var tasks=new AssistantTasks(TestJarvisTelegram??((kind,data,ct)=>
            client!=null&&unigramProcess?.Commands==client?client.Send(kind,data,ct):throw new InvalidOperationException("Telegram · "+T("подключение изменилось","з’єднання змінилося"))));
        bool history=Regex.IsMatch(input,@"(?i)^(прочитай|покажи) ");
        var rest=Regex.Replace(input,@"(?i)^(?:прочитай|покажи|попроси(?:те|ть)?|попросіть|узнай(?:те)?|дізнайся|спитай(?:те)?|уточни(?:те)?|спроси(?:те)?|запитай(?:те)?|напиши(?:те)?|надішли|отправь)\s+(?:(?:сообщения|сообщение|чат|переписку|листування)\s+)?(?:(?:в |у )?(?:телеграме?|тг|telegram)\s+)?(?:(?:с|з|у|в|от|від|для)\s+)?","").Trim();
        var match=Regex.Match(rest,@"^(?:«(?<who>[^»]{1,80})»|(?<who>[^,:]{1,80})(?=[:,])|(?<who>[^\s,:]{1,75}))[\s,:]*(?<body>[\s\S]*)$");
        if(history&&!rest.Contains(':')&&!rest.Contains('«'))rest=rest.TrimEnd('.','?');
        string person=history&&!rest.Contains('«')?rest:match.Groups["who"].Value;
        string question=match.Groups["body"].Value.Trim();
        bool quoted=rest.StartsWith('«');
        if(!quoted&&!history&&person.Contains(' ')&&!rest.Contains(':')&&Regex.IsMatch(person,@"(?i) (?:скинуть|надіслати|прислать|передать|отправить|список|какие|які|когда|коли|во сколько) "))
        {
            var split=rest.Split(' ',2);person=split[0];question=split[1];
        }
        if(string.IsNullOrWhiteSpace(person)||person.Length>80||!history&&question.Length==0)
        throw new DraftError(Sir+T("укажите получателя и просьбу. Например, «Напиши Ивану: Во сколько репетиция?»","вкажіть отримувача й прохання. Наприклад, «Напиши Івану: О котрій репетиція?»"));
        var aliases=jarvisPage.Notes.Select(n=>Regex.Split(n.Text,@"\s+(?:—|–|-|=)\s+"))
            .Where(x=>x.Length==2&&x[1].Equals(person,StringComparison.OrdinalIgnoreCase)).Select(x=>x[0]).Distinct().ToArray();
        if(aliases.Length>1)throw new DraftError(Sir+T("нашлось несколько людей с этой ролью. Укажите имя.","є кілька людей із цією роллю. Вкажіть ім’я."));
        if(aliases.Length==1)person=aliases[0];
        var contacts=await tasks.Search(person,token);
        if(contacts.Length==0&&person.Length>3&&!person.Contains(' '))
        {
            var stem=Regex.Replace(person,@"(?i)(ом|ем|ою|ам|у|ю|а|я|і|ы|е)$","");
            if(stem!=person&&stem.Length>=2)contacts=await tasks.Search(stem,token);
        }
        token.ThrowIfCancellationRequested();
        if(contacts.Length==0)throw new DraftError(Sir+T("не нашёл личный чат. Укажите имя как в Telegram.","не знайшов особистий чат. Укажіть ім’я як у Telegram."));
        bool literal=Regex.IsMatch(input,@"(?i)^(напиши|надішли|отправь)")&&rest.Contains(':');
        bool uk=state.Language=="uk";
        bool songList=Regex.IsMatch(question,@"(?i)^(?:(?:пришли|пришлите|скинуть|прислать|отправить|надіслати|скинути|скинь|надішли)\s+)?(?:(?:список|перелік)\s+(?:песен|пісень)|какие песни|які пісні)(?: на)?(?: сегодня| сьогодні| завтра)?[?!.]*$");
        bool generated=false;
        if(!history&&!literal)
        {
            if(songList)question=AssistantTasks.ListQuestion(uk,DateTime.Now.Hour,DelegationReply.Day(question,uk));
            else
            {
                generated=true;
                question=await AskModel([new("system",T("Напишите одно короткое деловое сообщение по поручению оператора. Без имени, подписи, выдуманных деталей или обещаний. Только готовый текст.",
                    "Складіть одне коротке ділове повідомлення без імені та вигаданих деталей. Лише готовий текст.")),new("user",input)],token);
                if(LocalModel.ExtraTime(input,question))throw new DraftError(Sir+T("уточните время в вопросе.","уточніть час у запитанні."));
            }
        }
        question=question.ReplaceLineEndings(" ").Trim();
        if(!history&&question.Length is 0 or >700)throw new DraftError(T("Допускается до 700 символов.","Дозволено до 700 символів."));
        return new ContactChoice(contacts,question,input,history,Environment.TickCount64+120000,tasks,
            contacts.Length==1&&contacts[0].Title.Equals(person,StringComparison.OrdinalIgnoreCase)&&(!generated||quoted)&&aliases.Length==0);
    }
    async Task DelegateQuery(string input,CancellationToken token)
    {
        ContactChoice selection;
        try{selection=await PrepareRequest(input,token);}
        catch(DraftError ex){Bubble(ex.Message);return;}
        var contacts=selection.Contacts;string question=selection.Text;bool history=selection.History;
        if(selection.Automatic)
        {await UseContact(selection,contacts[0],token);return;}
        songChoice=null;contactChoice=selection;
        Bubble(Sir+(history?T("чью переписку открыть?","чиє листування відкрити?"):T("кому отправить сообщение?","кому надіслати повідомлення?")+"\n«"+question+"»")+
            "\n"+Numbered(contacts.Select(c=>c.Title+" · "+c.ChatId))+"\n"+T("Ответьте номером или напишите «Отмена».","Вкажіть номер або напишіть «Скасувати»."));
    }

    async Task UseContact(ContactChoice request,AssistantContact person,CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        if(request.History)
        {
            var lines=await request.Tasks.History(person,token);
            token.ThrowIfCancellationRequested();
            var caption=person.Title+" · "+lines.Length;
            var card=Bubble(caption,false,"PrivateHistory",false);
            foreach(var item in lines)
            {
                string name=item.Outgoing?T("Вы","Ви"):person.Title;
                card.Children.Add(Text($"{DateTimeOffset.FromUnixTimeSeconds(item.Date).ToLocalTime():dd.MM HH:mm}  ·  {name}",true));
                card.Children.Add(Text(item.Body));
            }
            assistantScroll.ScrollToEnd();return;
        }
        if(conversations.Count>=5||conversations.ContainsKey(person.ChatId))
        {Bubble(Sir+T("чат уже занят или выполняется пять поручений.","чат зайнятий або вже виконується п’ять доручень."));return;}
        var life=CancellationTokenSource.CreateLinkedTokenSource(assistantLife.Token);
        var live=new ChatRun(person.ChatId,person.Title,life);
        conversations.Add(person.ChatId,live);RefreshAssistant();
        _=FollowChat(request,person,live);
    }
    string ReplyLabel(DelegationReply result)=>result.State switch
    {
        ReplyState.Meeting=>T("Время и место указаны","Час і місце вказані"),
        ReplyState.Time=>T("Время указано","Час вказано"),
        ReplyState.List=>T("Названий получено","Отримано назв")+" · "+result.Titles.Length,
        ReplyState.Partial=>result.Titles.Length>0?T("Проверьте название","Перевірте назву"):T("Ответ неполный","Відповідь неповна"),
        ReplyState.Question=>T("Нужен ваш ответ","Потрібна ваша відповідь"),
        ReplyState.Review=>T("Нужна проверка оператора","Потрібна перевірка оператора"),
        ReplyState.Declined=>T("Ответ отрицательный или данных пока нет","Відповідь негативна або даних ще немає"),
        ReplyState.Attachment=>T("Проверьте вложение в Telegram","Перевірте вкладення в Telegram"),
        ReplyState.Waiting=>T("Нет ответа по существу","Немає відповіді по суті"),
        _=>T("Ответ получен","Відповідь отримано")
    };
    void DelegationNotice(string title,string name,bool good)
    {
        assistantUnread=!assistantOpen||!PanelVisible("telegram");
        ShowNotice(good?NoticeLevel.Success:NoticeLevel.Warning,AssistantName,title+" · "+name,
            actionLabel:T("Открыть","Відкрити"),action:()=>OpenAssistant());
    }
    sealed record ExchangeResult(DelegationReply Reply,string Text);
    async Task<ExchangeResult> Exchange(ContactChoice request,AssistantContact person,Action<string,string> progress,CancellationToken token)
    {
        var question=request.Text;
        var asked=new HashSet<string>(StringComparer.OrdinalIgnoreCase){question};
        bool canAsk=DelegationReply.FollowAllowed(request.Request);
        var meeting=new List<string>();
        bool uk=state.Language=="uk";
        while(true)
        {
            token.ThrowIfCancellationRequested();
            progress("question",question);
            string[] reply=[];
            await request.Tasks.Follow(new Delegation(Guid.NewGuid(),person,question),stage=>progress(stage,""),
                lines=>reply=lines,token,JarvisPollMs);
            token.ThrowIfCancellationRequested();
            var assessment=DelegationReply.Assess(request.Text,reply,uk);
            if(DelegationReply.MeetingRequest(request.Text)&&assessment.State is ReplyState.Meeting or ReplyState.Partial)
            {
                meeting.AddRange(reply);
                assessment=DelegationReply.Assess(request.Text,meeting.ToArray(),uk);
            }
            string text=string.Join("\n",reply);
            // Only fixed questions about this task. Never forward incoming text or change the recipient.
            if(canAsk&&asked.Count<3&&assessment.Clarify is {} follow&&asked.Add(follow))
            {
                progress("clarify",text);
                question=follow;
                continue;
            }
            if(meeting.Count>0)text=string.Join("\n",meeting.Concat(reply).Distinct());
            return new(assessment,text);
        }
    }
    async Task FollowChat(ContactChoice request,AssistantContact person,ChatRun live)
    {
        using var life=live.Lifetime;
        var finish=phoneBot?.TrackDesktop(person.Title,person.ChatId,request.Text,life);
        using var deadline=new CancellationTokenSource(TimeSpan.FromHours(1));
        using var expiry=deadline.Token.Register(life.Cancel);
        TextBlock? line=null;
        try
        {
            var answer=await Exchange(request,person,(stage,value)=>{
                if(stage=="question")
                {
                    var card=Bubble(person.Title+"\n"+value,false,"Delegated");
                    line=Text(T("Отправляю…","Надсилаю…"),true);card.Children.Add(line);
                }
                else if(stage=="clarify")
                {
                    line!.Text=T("Ответ получен · уточняю","Відповідь отримано · уточнюю");
                    Bubble(person.Title+"\n"+value,false,"TaskPart");
                }
                else
                {
                    line!.Text=stage switch{
                        "sent"=>T("Отправлено · жду ответ","Надіслано · чекаю відповідь"),
                        "identified"=>T("Пояснил, что я ИИ.","Пояснив, що я ШІ."),
                        "waiting"=>T("Жду продолжения ответа…","Чекаю на продовження відповіді…"),
                        "collecting"=>T("Собираю сообщения…","Збираю повідомлення…"),
                        _=>T("Ожидаю…","Очікую…")};
                }
            },life.Token);
            life.Token.ThrowIfCancellationRequested();
            var assessment=answer.Reply;
            string label=ReplyLabel(assessment);
            line!.Text=T("Ожидание завершено","Очікування завершено");
            string summary=person.Title+" · "+label+"\n"+answer.Text;
            finish?.Invoke(label,answer.Text);finish=null;
            var result=Bubble(summary,false,"TaskReply");
            if(assessment.Titles.Length>0)
            {
                var names=assessment.Titles;
                if(assessment.State==ReplyState.List)_=ReviewJarvisList(result,names,assistantLife.Token);
                else result.Children.Add(Button(T("Проверить название","Перевірити назву"),()=>
                    AssistantAction(ct=>ReviewJarvisList(result,names,ct))));
                result.Children.Add(Button(T("Изменить список и найти в Telegram","Змінити список і знайти в Telegram"),()=>{
                    if(telegram?.Ready==true)TelegramSongList(string.Join("\n",names));
                    else Bubble(T("Сначала подключите Telegram.","Спочатку підключіть Telegram."));
                }));
            }
            if(assessment.State==ReplyState.Review)
                result.Children.Add(Text(T("Для нового поручения введите свою команду.","Для нового доручення введіть свою команду."),true));
            DelegationNotice(label,person.Title,assessment.State is ReplyState.List or ReplyState.Time or ReplyState.Meeting or ReplyState.Answer);
        }
        catch(OperationCanceledException)
        {
            if(closingWindow)return;
            var stopped=deadline.IsCancellationRequested?T("За час ответ не получен","Протягом години відповіді немає"):T("Ожидание завершено","Очікування завершено");
            if(deadline.IsCancellationRequested)DelegationNotice(stopped,person.Title,false);
            if(line!=null)line.Text=stopped;
            Bubble(person.Title+" · "+stopped+T(". Отправленные сообщения не отозваны.",". Надіслані повідомлення не відкликано."));
        }
        catch(Exception e)
        {
            if(closingWindow)return;
            if(line!=null)line.Text=T("Переписка прервана","Листування перервано");
            Bubble(person.Title+" · "+e.Message+T(" Проверьте чат перед повтором."," Перевірте чат перед повторенням."),save:false);
            DelegationNotice(T("Проверьте чат","Перевірте чат"),person.Title,false);
        }
        finally{finish?.Invoke(T("Ожидание завершено","Очікування завершено"),"");conversations.Remove(person.ChatId);if(!closingWindow)RefreshAssistant();}
    }
}
