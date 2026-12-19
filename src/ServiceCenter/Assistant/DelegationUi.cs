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
    sealed record ContactChoice(AssistantContact[] Contacts,string Text,string Request,bool History,long Until,AssistantTasks Tasks);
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
    async Task DelegateQuery(string input,CancellationToken token)
    {
        var client=unigramProcess?.Commands;
        if(client==null&&TestJarvisTelegram==null){Bubble(Sir+T("сначала войдите в Telegram.","спершу увійдіть у Telegram."));return;}
        var tasks=new AssistantTasks(TestJarvisTelegram??((kind,data,ct)=>
            client!=null&&unigramProcess?.Commands==client?client.Send(kind,data,ct):throw new InvalidOperationException("Telegram · "+T("подключение изменилось","з’єднання змінилося"))));
        bool history=Regex.IsMatch(input,@"(?i)^(прочитай|покажи) ");
        var rest=Regex.Replace(input,@"(?i)^(?:прочитай|покажи|попроси(?:те|ть)?|уточни(?:те)?|спроси(?:те)?|запитай(?:те)?|напиши(?:те)?|надішли|отправь)\s+(?:(?:сообщения|сообщение|чат|переписку|листування)\s+)?(?:(?:в |у )?(?:телеграме?|тг|telegram)\s+)?(?:(?:с|з|у|в|от|від|для)\s+)?","").Trim();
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
        {Bubble(Sir+T("укажите получателя и просьбу. Например, «Напиши Ивану: Во сколько репетиция?»","вкажіть отримувача й прохання. Наприклад, «Напиши Івану: О котрій репетиція?»"));return;}
        var aliases=jarvisPage.Notes.Select(n=>Regex.Split(n.Text,@"\s+(?:—|–|-|=)\s+"))
            .Where(x=>x.Length==2&&x[1].Equals(person,StringComparison.OrdinalIgnoreCase)).Select(x=>x[0]).Distinct().ToArray();
        if(aliases.Length>1){Bubble(Sir+T("нашлось несколько людей с этой ролью. Укажите имя.","є кілька людей із цією роллю. Вкажіть ім’я."));return;}
        if(aliases.Length==1)person=aliases[0];
        var contacts=await tasks.Search(person,token);
        if(contacts.Length==0&&person.Length>3&&!person.Contains(' '))
        {
            var stem=Regex.Replace(person,@"(?i)(ом|ем|ою|ам|у|ю|а|я|і|ы|е)$","");
            if(stem!=person&&stem.Length>=2)contacts=await tasks.Search(stem,token);
        }
        token.ThrowIfCancellationRequested();
        if(contacts.Length==0){Bubble(Sir+T("не нашёл личный чат. Укажите имя как в Telegram.","не знайшов особистий чат. Укажіть ім’я як у Telegram."));return;}
        bool literal=Regex.IsMatch(input,@"(?i)^(напиши|надішли|отправь)")&&rest.Contains(':');
        bool songList=Regex.IsMatch(question,@"(?i)(список|перелік)\s+(пес|піс)|какие песни|які пісні")&&
            !Regex.IsMatch(question,@"(?i)завтра|неділ|воскре|суб[бо]|пятни|п’ятни|\d|после|кроме");
        bool generated=false;
        if(!history&&!literal)
        {
            if(songList)question=AssistantTasks.ListQuestion(state.Language=="uk",DateTime.Now.Hour);
            else
            {
                generated=true;
                question=await AskModel([new("system",T("Напишите одно короткое деловое сообщение по поручению оператора. Без имени, подписи, выдуманных деталей или обещаний. Только готовый текст.",
                    "Складіть одне коротке ділове повідомлення без імені та вигаданих деталей. Лише готовий текст.")),new("user",input)],token);
                if(LocalModel.ExtraTime(input,question)){Bubble(Sir+T("уточните время в вопросе.","уточніть час у запитанні."));return;}
            }
        }
        question=question.ReplaceLineEndings(" ").Trim();
        if(!history&&question.Length is 0 or >700){Bubble(T("Допускается до 700 символов.","Дозволено до 700 символів."));return;}
        var selection=new ContactChoice(contacts,question,input,history,Environment.TickCount64+120000,tasks);
        if(contacts.Length==1&&contacts[0].Title.Equals(person,StringComparison.OrdinalIgnoreCase)&&(!generated||quoted)&&aliases.Length==0)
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
    async Task FollowChat(ContactChoice request,AssistantContact person,ChatRun live)
    {
        using var life=live.Lifetime;
        life.CancelAfter(TimeSpan.FromHours(1));
        var question=request.Text;
        try
        {
            for(int round=0;round<2;round++)
            {
                life.Token.ThrowIfCancellationRequested();
                var card=Bubble(person.Title+"\n"+question,false,"Delegated");
                var line=Text(T("Отправляю…","Надсилаю…"),true);card.Children.Add(line);
                string[] reply=[];
                await request.Tasks.Follow(new Delegation(Guid.NewGuid(),person,question),stage=>
                {
                    line.Text=stage switch{
                        "sent"=>T("Отправлено · жду ответ","Надіслано · чекаю відповідь"),
                        "identified"=>T("Пояснил, что я ИИ.","Пояснив, що я ШІ."),
                        _=>T("Ожидаю…","Очікую…")};
                },lines=>reply=lines,life.Token,JarvisPollMs);
                life.Token.ThrowIfCancellationRequested();
                line.Text=T("Ответ получен","Відповідь отримано");
                string text=string.Join("\n",reply);
                var result=Bubble(person.Title+"\n"+text,false,"TaskReply");
                bool songList=Regex.IsMatch(request.Request,@"(?i)пес[ен]|піс[не]");
                if(songList)OfferList(result,text);
                assistantUnread=!assistantOpen||!PanelVisible("telegram");
                ShowNotice(NoticeLevel.Success,AssistantName,T("Получен ответ · ","Отримано відповідь · ")+person.Title,
                    actionLabel:T("Открыть","Відкрити"),action:()=>OpenAssistant());
                if(Regex.IsMatch(text,@"(?i)\b(попроси|покажи|отправь|скажи|сделай|добавь|удали|прочитай|запусти|выведи|надішли|передай|виведи|додай|видали|перейди|запомни|срочно|зроби)\b"))
                {
                    result.Children.Add(Text(T("Новая просьба. Для выполнения введите свою команду.","Нове прохання. Для виконання введіть свою команду."),true));
                    break;
                }
                if(round!=0)break;
                string plain=BibleText.Normalize(text);
                if(songList&&Regex.IsMatch(plain,@"^(на сегодня|на сьогодні|за какой день|на який день|какой список|який список)$")&&
                    Regex.IsMatch(request.Text,@"(?i)сегодня|сьогодні"))
                    question=T("Нужен список песен на сегодня, пожалуйста.","Потрібен список пісень на сьогодні, будь ласка.");
                else if(Regex.IsMatch(request.Text,@"(?i)во сколько|о котрій|время начала|час початку")&&
                    Regex.IsMatch(plain,@"^(да|так|будет|буде|вечером|ввечері|утром|вранці)$"))
                    question=T("Уточните, пожалуйста, точное время начала.","Уточніть, будь ласка, точний час початку.");
                else break;
            }
        }
        catch(OperationCanceledException){if(!closingWindow)Bubble(person.Title+T(" · ожидание завершено. Сообщение не отозвано."," · очікування завершено. Повідомлення не відкликане."));}
        catch(Exception e){if(!closingWindow)Bubble(e.Message+T(" Проверьте чат перед повтором."," Перевірте чат перед повторенням."),save:false);}
        finally{conversations.Remove(person.ChatId);if(!closingWindow)RefreshAssistant();}
    }
}
