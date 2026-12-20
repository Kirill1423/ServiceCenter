// SPDX-License-Identifier: GPL-3.0-only
using System.Text.Json;
using System.Text.RegularExpressions;

namespace ServiceCenter.Assistant;

internal sealed record JarvisStep(string Kind,string Arg="",int Number=0);
internal static class JarvisPlan
{
    const RegexOptions I=RegexOptions.IgnoreCase|RegexOptions.CultureInvariant;
    static Match Read(string q,string pattern)=>Regex.Match(q,pattern,I,TimeSpan.FromMilliseconds(200));
    static bool Has(string q,string pattern)=>Read(q,pattern).Success;
    internal static string Clean(string input)=>Read(input.Trim(),
        @"^(?:(?:джарвис|джарвіс|jarvis|пожалуйста|будь ласка|можешь|можете|можеш|прошу)[\s,!:]+)*([\s\S]*)$").Groups[1].Value.Trim();
    internal static bool IsNote(string query)=>Has(Clean(query),@"^(?:запомни|запам[’']?ятай)\b");
    internal static bool Contact(string text)=>Has(text,@"^(?:попроси(?:те|ть)?|уточни(?:те)?|спроси(?:те)?|запитай(?:те)?|напиши(?:те)?|надішли|отправь (?:сообщение|в тг)|прочитай (?:переписку|чат|сообщения|листування)|покажи (?:переписку|листування|сообщения))\b")&&
        !Has(text,@"^(?:напиши|напишите)\s+(?:мне|мені|текст|приглашение|ответ|вопрос|пример|черновик|песню|пісню|запрошення)\b");
    static int Index(string input)
    {
        var value=Read(input,@"\b(\d{1,4}|перв\w*|перш\w*|втор\w*|друг(?:ий|у|а|ого)|трет\w*|четвер\w*|пят\w*|п’ят\w*)\b").Value;
        if(int.TryParse(value,out var n))return n;
        return value.ToLowerInvariant() switch
        {
            var x when x.StartsWith("пер")=>1,var x when x.StartsWith("втор")||x.StartsWith("друг")=>2,
            var x when x.StartsWith("трет")=>3,var x when x.StartsWith("чет")=>4,""=>0,_=>5
        };
    }
    // Only a complete reply to a displayed list can select a file. Never scan prose for numbers.
    internal static JarvisStep? Selection(string reply,int count)
    {
        if(reply.Length>180)return null;
        var q=Read(Clean(reply),@"^(.+?)(?:,?\s+(?:пожалуйста|будь ласка))?[.!]?$").Groups[1].Value;
        if(Has(q,@"^(?:отмена|отмени|передумал[аи]?|скасувати|скасуй|не надо|не треба)$"))return new("cancel");
        var m=Read(q,@"^(?:(?:давай|тогда|тоді|выбираю|обираю|возьми|візьми|ну)\s+)?(?:(?<verb>открой|відкрий|добавь|додай|поставь|постав|закинь)\s+)?(?:(?:вариант|варіант|номер|песню|пісню|№)\s*)?(?<n>\d{1,3}|[\p{L}’']+)(?:\s+(?:вариант|варіант|песню|пісню))?(?<queue>\s+(?:в очередь|[ву] чергу))?$");
        if(!m.Success)return null;
        var word=m.Groups["n"].Value.ToLowerInvariant().Replace('ё','е').Replace('’','\'');
        int n=word switch{
            "первую" or "первая" or "первый" or "першу" or "перша" or "перший"=>1,
            "второй" or "вторую" or "вторая" or "другий" or "другу" or "друга"=>2,
            "третий" or "третью" or "третья" or "третю" or "третя" or "третій"=>3,
            "четвертый" or "четвертую" or "четвертая" or "четвертий" or "четверту" or "четверта"=>4,
            "пятый" or "пятую" or "пятая" or "п'ятий" or "п'яту" or "п'ята"=>5,
            "шестой" or "шестую" or "шестая" or "шостий" or "шосту" or "шоста"=>6,
            "седьмой" or "седьмую" or "седьмая" or "сьомий" or "сьому" or "сьома"=>7,
            "восьмой" or "восьмую" or "восьмая" or "восьмий" or "восьму" or "восьма"=>8,
            "последний" or "последнюю" or "последняя" or "останній" or "останню" or "остання"=>count,
            "предпоследнюю" or "предпоследний" or "передостанню" or "передостанній"=>count-1,
            _=>int.TryParse(word,out var value)?value:-1
        };
        if(n<0)return null;
        var verb=m.Groups["verb"].Value.ToLowerInvariant();
        bool queue=m.Groups["queue"].Success;
        if(queue&&verb is "открой" or "відкрий")return null;
        return new(queue||verb is "добавь" or "додай" or "поставь" or "постав" or "закинь"?"add":verb==""?"select":"open","",n);
    }
    internal static List<JarvisStep> Parse(string input)
    {
        string q=Clean(input);
        if(Has(q,@"(?:пока ничего не|нічого не роби|не выполняй|не виконуй|не отправляй|не надсилай|не показывай|не виводь|не выводи|пока не надо|только черновик|лише чернетка)"))return [];
        if(IsNote(q))return [new("remember",Read(q,@"^\S+?[\s,:]+([\s\S]+)$").Groups[1].Value.Trim())];
        if(Has(q,@"^(?:создай|сделай|створи|зроби|подготовь)\b")&&Has(q,@"(версии|версії|презентац|хромаке|для зала|для залу)"))
            return [new("create",q)];
        if(Has(q,@"^(?:исправь|исправьте|замени|замените|виправ|заміни|замініть|отредактируй|відредагуй|проверь орфографию)\b"))return [new("edit",q)];
        if(Has(q,@"^(?:ничего не|пока не|не |нехай |если |якщо |объясни|поясни|что будет)"))return [];
        if(Contact(q))return [new("contact",q)];
        if(Has(q,@"\b(?:подготовиться к служению|підготуватися до служіння|проверить перед служением|перевірити перед служінням|(?:проверь|проверить|проверьте|перевір|перевірити) готовн[оі]ст[ьі]?|готовы ли мы к служению|готові до служіння)\b"))return [new("preflight")];
        var ask=Read(q,@"^(?:(?:скажи|подскажи|расскажи|підкажи|скажи мені|покажи|нагадай|напомни)[, ]+)?(?:пожалуйста,? |будь ласка,? )?(.*?)[?!.]*$").Groups[1].Value;
        if(Has(ask,@"^(?:что|какие песни|какие у нас песни|що|які пісні|які у нас пісні) (?:у нас |у меня |в нас |у мене )?(?:сейчас |сегодня |зараз |сьогодні )?(?:стоит |есть |є )?(?:в очереди|[ву] черзі)(?: песен| пісень)?$"))return [new("queue")];
        if(Has(ask,@"^(?:сколько|скільки) (?:у нас |в нас )?(?:песен|пісень)(?: у нас| в нас)?(?: сейчас| зараз)? (?:в очереди|[ву] черзі)$"))return [new("count")];
        if(Has(ask,@"^(?:какая (?:у нас )?песня (?:дальше|следующая|идет следующей)|какая следующая песня|яка (?:у нас )?пісня (?:далі|наступна)|яка наступна пісня|что дальше по очереди|що далі в черзі)(?: в очереди| [ву] черзі)?$"))return [new("nextTitle")];
        if(Has(q,@"^(?:как |як )"))return [];
        var internet=Read(q,@"^(?:найди|поищи|знайди|пошукай|проверь|пошукаймо)(?: информацию| інформацію)? (?:в |у )?(?:интернете|мережі|сети|інтернеті|википедии|вікіпедії)[,\s:]+(.+)$");
        if(internet.Success)return [new("web",internet.Groups[1].Value.Trim())];
        if(q.Contains('\n'))return [];
        var segments=Regex.Split(q,@"(?:,\s*|\s+)(?:(?:а |и |і )?(?:затем|потом|потім|дальше|после этого|після цього)\s+|(?:и|і|й)\s+(?=(?:перей|открой|відкрий|добав|додай|выведи|виведи|включи|вимкни|запусти|покажи|скрой|сховай|поставь|останов|попроси|уточни|спроси|запитай)))",I,TimeSpan.FromMilliseconds(150));
        if(segments.Length>6)return [];
        var plan=new List<JarvisStep>();
        foreach(var segment in segments)
        {
            var step=One(Clean(segment).TrimEnd('!','.',',','?').Trim());
            if(step==null)return [];
            plan.Add(step);
        }
        return plan;
    }
    static JarvisStep? One(string s)
    {
        if(Contact(s))return new("contact",s);
        if(Has(s,@"^(?:что ты (?:помнишь|запомнил)|память|пам[’']ять|що ти пам[’']ятаєш|покажи память)$"))return new("memory");
        if(Has(s,@"^(?:помощь|допомога|что ты умеешь|що ти вмієш|/help)$"))return new("help");
        if(Has(s,@"^(?:статус|что сейчас|что на экране|що на екрані|стан|проверь готовность)$"))return new("status");
        if(Has(s,@"^(?:останови ожидание|перестань ждать|припини очікування|отмени поручения)$"))return new("cancel");
        var swap=Read(s,@"^(?:поменяй|поміняй|поміняти) (?:местами|місцями) (?:песни |пісні )?(\d{1,3}) (?:и|і|та) (\d{1,3}) (?:в очереди|в черзі|у черзі)$");
        if(swap.Success)return new("swap",swap.Groups[2].Value,int.Parse(swap.Groups[1].Value));
        var remove=Read(s,@"^(?:убери|прибери) (?:из очереди |з черги )?(?:песню |пісню )?(\d{1,3})(?: из очереди| з черги)?$");
        if(remove.Success&&Has(s,"из очереди|з черги"))return new("unqueue","",int.Parse(remove.Groups[1].Value));
        if(Has(s,@"^(?:очередь|черга|(?:покажи |прочитай |что в |що в )?(?:очередь|очереди|чергу|черзі|список песен|список пісень)(?: песен| пісень)?)$"))return new("queue");
        if(Has(s,@"^(?:скрой|сховай|убери|прибери|отключи|вимкни)(?: (?:слайд|вывод|показ|текст|презентацию|презентацію|екран|экран))?(?: с экрана| з екрана| с проектора| з проєктора)?$|^(?:верни|поверни) фон$"))return new("hide");
        if(Has(s,@"^(?:(?:выведи|виведи|покажи|отправь)(?: (?:этот |текущий |цей |поточний )?(?:слайд|предпросмотр|стих|вірш|презентацию|презентацію|это|це))? )?(?:на (?:экране?|екран[і]?|проекторе?|проєкторі?)|в зал|у зал)$"))return new("project");
        if(Has(s,@"^(?:выведи|виведи|покажи) (?:видео|відео) на (?:экран|екран|проектор|проєктор)$"))return new("videoOut");
        if(Has(s,@"^(?:следующий|наступний|предыдущий|попередній) (?:пункт|этап|етап)(?: сценария| сценарію)?$"))
            return new("planMove","",Has(s,"^(?:след|наст)")?1:-1);
        if(Has(s,@"^(?:покажи |открой |відкрий )?(?:сценарий|сценарій|план служения|план служіння)$"))return new("plan");
        if(Has(s,@"^(?:перейди на |відкрий |открой |покажи )?(?:пункт|этап|етап) \d{1,3}(?: сценария| сценарію)?$"))return new("planIndex","",Index(s));
        if(Has(s,@"^(?:следующий|следующая|наступний|наступна|дальше|далее|назад|назад на один|предыдущий|попередній|попередня|предыдущая)(?: слайд| стих| вірш| сторінка| страница)?$"))
            return new("move","",Has(s,"^(назад|пред|попер)")?-1:1);
        if(Has(s,@"^(?:(?:открой|перейди|покажи|відкрий)(?: на| до)? )?(?:слайд(?: №?)?\d{1,4}|[\p{L}’\d]+ слайд)$")&&Index(s)>0)return new("slide","",Index(s));
        var media=Read(s,@"^(включи|увімкни|запусти|начни|відтвори|возобнови|продолжи|продовж|останови|зупини|приостанови|призупини|поставь на паузу|постав на паузу|пауза|стоп|поставь|постав)\s+(музык\w*|музик\w*|сопровождение|супровід|трек|відео|видео|ролик)( на паузу)?$");
        if(media.Success)
        {
            string verb=Has(s,"пауз|приостанов|призупин")?"Pause":Has(s,"^останов|^зупин|^стоп")?"Stop":"Play";
            return new((Has(media.Groups[2].Value,"видео|відео|ролик")?"video":"music")+verb);
        }
        if(Has(s,@"^(?:поставь|постав|добавь|додай|перенеси) (?:текущую |цю |эту )?(?:песню|пісню|презентацию|презентацію) (?:в|у) (?:сценарий|сценарій|план)$"))return new("planAdd");
        s=Regex.Replace(s,@"^(выведи|виведи|покажи) (на экране?|на екран[і]?|на проекторе?|на проєкторі?|в зал|у зал) (.+)$","$1 $3 $2",I);
        var scripture=Read(s,@"^(?:найди |покажи |открой |знайди |відкрий |выведи |виведи )?(?:(?:стих|вірш|в библии|в біблії) )?((?:[123]\s*)?\p{L}[\p{L} .’'а-яё-]{0,45}\s*\d{1,3}\s*:\s*\d{1,3})\s*(на экране?|на екран[і]?|на проекторе?|на проєкторі?|в зал|у зал)?$");
        if(scripture.Success)return new(scripture.Groups[2].Success&&Has(s,@"^(выведи|виведи|покажи) ")?"verseOut":"verse",scripture.Groups[1].Value);
        var words=Read(s,@"^(?:найди|знайди|покажи) (?:стих|вірш|в библии|в біблії)(?: по словам| за словами)?[ :]+(.+)$");
        if(words.Success)return new("verse",words.Groups[1].Value.Trim('«','»','"'));
        var index=Read(s,@"^(?:открой|відкрий|загрузи|подготовь|покажи)\s+(?:(?:песн[юя]|пісн[юя]|презентац\w+|номер) )?(\d+|\p{L}+)(?: песню| пісню| презентацию| презентацію)?(?: из очереди| з черги)?$");
        if(index.Success&&Index(index.Groups[1].Value)>0)return new("openIndex","",Index(index.Groups[1].Value));
        if(Has(s,@"^(?:следующая|следующую|наступна|наступну|предыдущая|предыдущую|попередня|попередню) (?:песня|песню|пісня|пісню)$"))return new("adjacent","",Has(s,"^(сле|нас)")?1:-1);
        var song=Read(s,@"^(открой|відкрий|найди|знайди|добавь|додай|поставь|закинь|підготуй|подготовь)(?: в очередь| у чергу| в чергу| в сценарий| у сценарій)?(?: песню| пісню| презентацию| презентацію)?[ :]+(.+?)(?: в очередь| у чергу| в чергу| в сценарий| у сценарій)?$");
        if(song.Success&&!Has(s,@"\b(на экран|на екран|проектор|проєктор|телеграм|интернет|інтернет|файл|настройки|чат|не надо|не потрібно)\b"))
        {
            string arg=song.Groups[2].Value.Trim('«','»','"',' ');
            if(arg.Length is >0 and <=160)return new(Has(s,"сценари|сценарі")?"planSong":Has(s,"очеред|чергу|^добавь|^додай|^закинь")?"add":
                Has(s,"^найди|^знайди")?"find":"open",arg);
        }
        return null;
    }
    internal static bool NeedsPlan(string query)=>query.Length<=600&&
        Has(query,@"\b(?:песн\w*|пісн\w*|очеред\w*|черг\w*|слайд\w*|предпросмотр\w*|перегляд\w*|стих\w*|вірш\w*|презентац\w*)\b")&&
        Has(query,@"\b(?:нужн\w*|надо|хочу|хотел\w*|хотіл\w*|потріб\w*|підгот\w*|подготов\w*|можно|можна|сможешь|зможеш|откры\w*|відкри\w*|добав\w*|додат\w*|выбер\w*|вибер\w*|перей\w*|постав\w*|найти|знайти|покаж\w*)\b")&&
        !Has(query,@"\b(?:не|если|якщо|объясни|поясни|расскажи|напиши|как|як|пример|приклад|черновик|чернетка|отправ\w*|надіш\w*|проектор\w*|проєктор\w*|зал|экран\w*|екран\w*|музык\w*|музик\w*)\b");

    internal static bool QueuePreview(string query)=>Has(query,@"\b(?:очеред\w*|черг\w*)\b")&&Has(query,@"\bслайд\w*\b");
    internal const string PreviewPrompt="""
        Извлеки два числа из просьбы оператора о предпросмотре. Ответ только JSON.
        song — номер песни в очереди, slide — номер слайда в этой песне. Считай от единицы.
        Если какой-то номер не указан или их несколько, запиши 0 для этого поля.
        Не подставляй номера по умолчанию. Если просят не открывать или выполнить другое действие, верни оба нуля.
        «Потрібна третя пісня з черги на шостому слайді» → {"song":3,"slide":6}
        """;
    internal static JarvisStep[] PreviewSuggestion(string answer)
    {
        try
        {
            using var json=JsonDocument.Parse(answer);
            var data=json.RootElement;
            if(data.ValueKind==JsonValueKind.Object&&data.EnumerateObject().Count()==2&&
                data.TryGetProperty("song",out var s)&&s.ValueKind==JsonValueKind.Number&&s.TryGetInt32(out int song)&&song is >0 and <=2000&&
                data.TryGetProperty("slide",out var n)&&n.ValueKind==JsonValueKind.Number&&n.TryGetInt32(out int slide)&&slide is >0 and <=2000)
                return [new("openIndex","",song),new("slide","",slide)];
        }
        catch(JsonException){}
        return [];
    }
    internal const string PlannerPrompt="""
        Преобразуй просьбу оператора в JSON-массив действий, без фраз и пояснений. Ничего не выполняй.
        Используй только действия из запроса. Не угадывай название, номер или недостающие данные.
        Открыть песню по номеру в очереди — openIndex, перейти на слайд — slide. Оба с number от 1.
        По названию нужны arg и действие open (предпросмотр), find (поиск), add (в очередь) или verse (поиск стиха).
        Список песен — queue, сценарий — plan, состояние — status. Не добавляй действия для контекста.
        Если запрос непонятен, вопрос о возможностях или требуется что-либо другое, верни [].
        «Подготовь третью песню со второго слайда» → [{"kind":"openIndex","number":3},{"kind":"slide","number":2}]
        «Хочу посмотреть песню Тиха ріка» → [{"kind":"open","arg":"Тиха ріка"}]
        «Мені потрібен четвертий слайд» → [{"kind":"slide","number":4}]
        """;
    // Generative plans are suggestions. They cannot acquire any external or projection capability.
    internal static JarvisStep[] Suggest(string answer)
    {
        try
        {
            var actions=JsonSerializer.Deserialize<JarvisStep[]>(answer,new JsonSerializerOptions{PropertyNameCaseInsensitive=true});
            if(actions is not {Length:>0 and <=5}||actions.Any(s=>s==null||s.Kind is not
                ("queue" or "open" or "find" or "add" or "slide" or "openIndex" or "verse" or "plan" or "status" or "planAdd")||
                s.Arg is not {Length:<=160}||s.Number is <0 or >2000))return [];
            foreach(var step in actions)
            {
                bool valid=step.Kind switch{
                    "slide" or "openIndex"=>step.Number>0&&step.Arg.Length==0,
                    "find" or "open" or "add" or "verse"=>step.Number==0&&!string.IsNullOrWhiteSpace(step.Arg)&&!step.Arg.Any(char.IsControl),
                    _=>step.Number==0&&step.Arg.Length==0
                };
                if(!valid)return [];
            }
            return actions;
        }
        catch(JsonException){return [];}
    }
}
