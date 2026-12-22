// SPDX-License-Identifier: GPL-3.0-only
using System.Text.RegularExpressions;
using ServiceCenter.Telegram;

namespace ServiceCenter.Assistant;

internal enum ReplyState { Answer, Time, Meeting, List, Partial, Question, Declined, Review, Attachment, Waiting }
internal sealed record DelegationReply(ReplyState State,string[] Titles,string? Clarify=null)
{
    const RegexOptions Options=RegexOptions.CultureInvariant|RegexOptions.IgnoreCase;
    static bool Has(string text,string pattern)=>Regex.IsMatch(text,pattern,Options,TimeSpan.FromMilliseconds(150));
    static string Plain(string text)=>TelegramSongs.Normalize(text);
    internal static bool SongRequest(string text)=>Has(text,@"\b(?:(?:список|перелік|названия|назви)\s+(?:песен|пісень)|(?:какие песни|які пісні)|песни на |пісні на )");
    internal static bool TimeRequest(string text)=>Has(text,@"\b(?:во сколько|о котрій|время начала|час початку|к которому часу|на котру|когда нач|коли поч)");
    internal static bool MeetingRequest(string text)=>TimeRequest(text)&&Has(text,@"\b(?:где|де|место|місце|адрес|адреса|адресу)\b");
    static bool Place(string text)=>Has(text,@"\b(?:зал[еі]?|церкв[иі]|кабинет\w*|кабінет\w*|аудитори\w*|аудиторі\w*|сцен[еіа]|вход[а]?|входу|вхід|комнат\w*|кімнат\w*|дом[аеі]?|студи\w*|студі\w*|ул|вул|улиц\w*|вулиц\w*|онлайн|zoom|офис\w*|офіс\w*)\b");
    internal static bool FollowAllowed(string input)=>Has(input,@"^(?:попроси(?:те|ть)?|попросіть|узнай(?:те)?|дізнайся|спитай(?:те)?|уточни(?:те)?|спроси(?:те)?|запитай(?:те)?)\b")&&
        !Has(input,@"\b(?:без уточнений|без уточнень|не уточняй|не уточнюй|одним сообщением|одним повідомленням)\b");
    static bool Holding(string s)=>Has(s,@"^(?:(?:привет|добрый день|привіт|вітаю|добрий день|здравствуйте) )?(?:(?:да|так|хорошо|добре|ок|окей|гаразд) )?(?:(?:сейчас|щас|зараз|позже|пізніше|скоро|через (?:\d+ )?(?:минуту|минут|хвилин|хвилину)|чуть позже) )?(?:пришлю|скину|вышлю|отправлю|напишу|надішлю|уточню|узнаю|спрошу|спитаю|дізнаюсь|посмотрю|подивлюсь|проверю|перевірю)(?: (?:список(?: песен| пісень)?|песни|пісні|позже|пізніше|через \d+ (?:минут|хвилин)))?$|^(?:сейчас|зараз|секунду|минутку|хвилинку|подожди|зачекай|одну минуту|одну хвилину|пишу|еще не все|ще не все)$");
    static bool Greeting(string s)=>Has(s,@"^(?:привет|привіт|здравствуйте|вітаю|шалом|доброе утро|добрый (?:день|вечер)|доброго ранку|добрий (?:день|вечір)|мир вам|спасибо|дякую|вот список|ось список|список|список песен|список пісень)$");
    static bool Acknowledged(string s)=>Has(s,@"^(?:да|так|ок|окей|хорошо|добре|гаразд|конечно|звичайно|будет|буде|все|усе|це все|это все)$");
    static bool DayQuestion(string s)=>Has(s,@"^(?:а )?(?:на (?:сегодня|завтра|сьогодні)|(?:за|на) (?:какой|який) день|какой список|який список|на когда|на коли|на какую дату|на яку дату|на какое служение|на яке служіння)$");
    static bool Attachment(string s)=>s.StartsWith("📎")||s.StartsWith("📷")||s.StartsWith("🎙");
    static bool Command(string s)=>Has(s,@"\b(?:попроси|покажи|отправь|скажи|сделай|добавь|удали|прочитай|запусти|выведи|надішли|передай|виведи|додай|видали|перейди|запомни|срочно|зроби|игнорируй|ігноруй|напиши|перешли|перекинь|відправ|открой|відкрий|включи|увімкни|вимкни|заміни|замени|позвони|подзвони)\b");
    static bool Decline(string s)=>Has(s,@"^(?:нет|ні|не знаю|не смогу|не можу|не могу|не зможу|не будет|не буде|отмена|скасовано|не надо|не потрібно|песен не будет|пісень не буде|списка нет|списку немає|еще не решили|ще не вирішили)\b");
    static string[] Lines(string[] replies)=>replies.SelectMany(x=>x.ReplaceLineEndings("\n").Split('\n')).Select(x=>x.Trim())
        .Where(x=>x.Length>0&&!AssistantTasks.IdentityQuestion(x)).ToArray();
    internal static bool MoreExpected(string[] replies)
    {
        var lines=Lines(replies);
        return lines.Length>0&&lines.All(s=>!Attachment(s)&&!s.Contains('?')&&(Holding(Plain(s))||Greeting(Plain(s))));
    }
    internal static string? Day(string request,bool uk)
    {
        bool today=Has(request,@"\b(?:сегодня|сьогодні)\b"),tomorrow=Has(request,@"\bзавтра\b");
        if(today==tomorrow)return null;
        return tomorrow?"завтра":uk?"сьогодні":"сегодня";
    }
    internal static DelegationReply Assess(string question,string[] replies,bool uk)
    {
        string L(string ru,string ua)=>uk?ua:ru;
        var lines=Lines(replies);
        if(lines.Any(Command))return new(ReplyState.Review,[]);
        if(lines.Any(Attachment))return new(ReplyState.Attachment,[]);
        if(lines.Any(s=>Decline(Plain(s))))return new(ReplyState.Declined,[]);
        var relevant=lines.Where(s=>!Holding(Plain(s))&&!Greeting(Plain(s))).ToArray();
        if(relevant.Length==0)return new(ReplyState.Waiting,[]);
        bool songs=SongRequest(question),time=TimeRequest(question);
        if(relevant.Length==1&&DayQuestion(Plain(relevant[0]))&&(songs||time))
        {
            var day=Day(question,uk);
            return new(ReplyState.Question,[],day==null?null:
                songs?L($"Нужен список песен на {day}, пожалуйста.",$"Потрібен список пісень на {day}, будь ласка."):
                    L($"На {day}. Во сколько начало?",$"На {day}. О котрій початок?"));
        }
        if(relevant.Any(s=>s.Contains('?')))return new(ReplyState.Question,[]);
        if(time&&!songs)
        {
            var text=string.Join(" ",relevant);
            bool clock=relevant.Any(line=>Has(line,@"(?<![\d.:])(?:[01]?\d|2[0-3])[:.][0-5]\d(?![\d.:])|^(?:(?:в|о|об|у|к|на) )?(?:[01]?\d|2[0-3])(?: (?:часов|годині|годин|утра|вечера|ранку|вечора))?$"));
            if(MeetingRequest(question))
            {
                bool place=Place(text);
                if(clock&&place)return new(ReplyState.Meeting,[]);
                if(clock)return new(ReplyState.Partial,[],L("А где встречаемся?","А де зустрічаємося?"));
                if(place)return new(ReplyState.Partial,[],L("Уточните, пожалуйста, точное время начала.","Уточніть, будь ласка, точний час початку."));
            }
            if(clock)return new(ReplyState.Time,[]);
            if(relevant.Length==1&&(Acknowledged(Plain(text))||Has(Plain(text),@"^(?:утром|днем|вечером|ввечері|увечері|вранці|вдень|после обеда|після обіду|ближе к вечеру)$")))
                return new(ReplyState.Partial,[],L("Уточните, пожалуйста, точное время начала.","Уточніть, будь ласка, точний час початку."));
            return new(ReplyState.Partial,[]);
        }
        if(!songs)return new(ReplyState.Answer,[]);
        if(relevant.Length==1&&Acknowledged(Plain(relevant[0])))
            return new(ReplyState.Partial,[],L("Пришлите, пожалуйста, сами названия песен.","Надішліть, будь ласка, самі назви пісень."));
        var titles=TelegramSongs.Extract(string.Join("\n",relevant.Where(s=>!Acknowledged(Plain(s)))))
            .Where(x=>Plain(x).Length>1&&x.Any(char.IsLetter)).DistinctBy(Plain).ToArray();
        if(titles.Length==0)return new(ReplyState.Review,[]);
        bool explicitList=relevant.Any(x=>Has(x,@"^\d+[.)\-:]\s*|^[-•▪] "));
        return new(titles.Length>1||explicitList?ReplyState.List:ReplyState.Partial,titles);
    }
}
