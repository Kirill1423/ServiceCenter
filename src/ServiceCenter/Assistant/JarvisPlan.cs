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
    // Generative plans are suggestions. They cannot acquire any external or projection capability.
    internal static JarvisStep[] Suggest(string answer)
    {
        try
        {
            var actions=JsonSerializer.Deserialize<JarvisStep[]>(answer,new JsonSerializerOptions{PropertyNameCaseInsensitive=true});
            if(actions is not {Length:>0 and <=5}||actions.Any(s=>s==null||s.Kind is not
                ("queue" or "open" or "find" or "add" or "slide" or "openIndex" or "verse" or "plan" or "status" or "planAdd")||
                s.Arg is not {Length:<=160}||s.Number is <0 or >2000))return [];
            return actions;
        }
        catch(JsonException){return [];}
    }
}
