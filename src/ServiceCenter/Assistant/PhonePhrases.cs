// SPDX-License-Identifier: GPL-3.0-only
using System.Text.RegularExpressions;

namespace ServiceCenter.Assistant;

internal static class PhonePhrases
{
    static readonly string[] numbers=[
        "первый|первую|первому|перший|першу|першого","второй|вторую|второму|другий|другу|другого",
        "третий|третью|третьему|третій|третю|третього","четвертый|четвертую|четвертий|четверту",
        "пятый|пятую|п'ятий|п'яту","шестой|шестую|шостий|шосту","седьмой|седьмую|сьомий|сьому",
        "восьмой|восьмую|восьмий|восьму","девятый|девятую|дев'ятий|дев'яту","десятый|десятую|десятий|десяту"];
    internal static int Position(string word)
    {
        if(int.TryParse(word,out int n))return n is >0 and <=99999?n:0;
        return 1+Array.FindIndex(numbers,row=>row.Split('|').Contains(word));
    }
    internal static PhoneTarget? Destination(string s)=>s.ToLowerInvariant().Trim().TrimEnd('.','!') switch{
        "зал" or "в зале" or "у залі" or "основной" or "основной пк" or "основний пк"=>PhoneTarget.Primary,
        "трансляция" or "трансляція" or "на трансляции" or "на трансляції" or "второй" or "второй пк" or "другий пк"=>PhoneTarget.Secondary,
        "оба" or "оба пк" or "обидва" or "обидва пк"=>PhoneTarget.Both,_=>null};
    internal static PhoneAction? ActionFor(string cmd)=>cmd switch{
        "/stanza"=>PhoneAction.Stanza,"/chorus"=>PhoneAction.Chorus,"/slide"=>PhoneAction.Slide,
        "/stopbackground"=>PhoneAction.StopBackground,"/song"=>PhoneAction.OpenNamed,
        "/queue"=>PhoneAction.Queue,"/open"=>PhoneAction.Open,"/find"=>PhoneAction.Find,
        "/verse"=>PhoneAction.Verse,"/music"=>PhoneAction.Music,"/video"=>PhoneAction.Video,"/shot"=>PhoneAction.Shot,
        "/status"=>PhoneAction.Status,"/show"=>PhoneAction.Show,"/hide"=>PhoneAction.Hide,
        "/next"=>PhoneAction.Next,"/prev"=>PhoneAction.Previous,_=>null};

    // Only complete operator requests can become commands. Never interpret a model reply.
    public static (string Command,PhoneTarget? Target)? Parse(string input)
    {
        if(input.Length is 0 or >320||input.StartsWith('/')||input.IndexOfAny(['\r','\n'])>=0)return null;
        string s=Regex.Replace(input.ToLowerInvariant().Replace('ё','е').Replace('’','\''),@"\s+"," ").Trim().TrimEnd('.','!').TrimEnd();
        s=Regex.Replace(s,@"^(?:(?:джарвис|джарвіс|jarvis|пожалуйста|будь ласка),? )+","");
        s=Regex.Replace(s,@",? (?:пожалуйста|будь ласка)$","");
        const string pc=@"(?:(?:только|лише|тільки) )?(?:на (?<pc>основном|основному|первом|першому|втором|другому|обоих|обох|1|2) (?:пк|компьютере|комп'ютері|компьютерах|комп'ютерах)|(?<pc>в зале|в зал|у залі|на трансляции|на трансляцию|на трансляції|на трансляцію))";
        var m=Regex.Match(s,"^"+pc+@",? | "+pc+@"(?=\??$)");
        PhoneTarget? target=null;
        if(m.Success)
        {
            target=m.Groups["pc"].Value switch{
                "обоих" or "обох"=>PhoneTarget.Both,
                "втором" or "другому" or "2" or "на трансляции" or "на трансляцию" or "на трансляції" or "на трансляцію"=>PhoneTarget.Secondary,
                _=>PhoneTarget.Primary};
            s=s.Remove(m.Index,m.Length);
        }
        if(Regex.IsMatch(s,@"^(?:что|що) (?:(?:сейчас|зараз) )?(?:показывается|показується|на экране|на екрані|показывают|показують)\??$"))
            return ("/status",target);
        if(s is "останови музыку и верни фон" or "останови музыку и скрой слайд" or "зупини музику і поверни фон" or "зупини музику та поверни тло")
            return ("/stopbackground",target);
        s=Regex.Replace(s,@"^(?:а теперь |теперь |а тепер |тепер |нет, |ні, |еще раз |ще раз )","");
        s=Regex.Replace(s,@"^(?:повтори|повторити) (?=(?:припев|приспів|куплет|слайд|[\p{L}]+ куплет)\b)","покажи ");
        var part=Regex.Match(s,@"^(?:покажи|выведи|виведи|перейди на|вернись к|повернись до) (?:(?<n>[\p{L}'\d]+) )?(?<part>куплету?|приспів|припев|слайд)(?: (?<after>\d+))?(?: на экран| на екран)?$");
        if(part.Success&&!(part.Groups["n"].Success&&part.Groups["after"].Success))
        {
            string token=part.Groups["n"].Value+part.Groups["after"].Value;
            int n=token==""?1:Position(token);
            string section=part.Groups["part"].Value;
            if(n>0&&(section!="слайд"||token!=""))
                return (section switch{"слайд"=>"/slide "+n,"припев" or "приспів"=>"/chorus "+n,_=>"/stanza "+n},target);
        }
        var song=Regex.Match(s,@"^(?:открой|відкрий|давай|подготовь|підготуй|мне нужна|мені потрібна)(?: мне| мені)? (?:(?<n>[\p{L}'\d]+) )?(?:песн[яю]|пісн[яю]|презентаци[яю]|презентаці[яю])?(?: ?(?:под номером |за номером |номер |№ ?)?(?<after>\d+))?(?: из очереди| з черги)?$");
        if(song.Success&&!(song.Groups["n"].Success&&song.Groups["after"].Success))
        {
            int index=Position(song.Groups["n"].Value+song.Groups["after"].Value);
            if(index>0)return ("/open "+index,target);
        }
        var byName=Regex.Match(s,@"^(открой|відкрий|найди|знайди) (?:песню|пісню) [«""]([^«»""]{1,100})[»""]$");
        if(byName.Success)return ((byName.Groups[1].Value.EndsWith("ди")?"/songs ":"/song ")+byName.Groups[2].Value,target);
        string? cmd=s switch{
            "статус" or "стан" or "состояние" or "покажи статус" or "покажи состояние" or "покажи стан" or "что на экране?" or "що на екрані?"=>"/status",
            "очередь" or "черга" or "покажи очередь" or "покажи очередь песен" or "покажи чергу" or "покажи чергу пісень"=>"/queue",
            "пришли снимок экрана" or "пришли скриншот" or "надішли знімок екрана" or "надішли скриншот"=>"/shot",
            "на экран" or "на екран" or "покажи слайд" or "выведи на экран" or "покажи текущий слайд" or "выведи слайд на экран" or "виведи на екран" or "виведи слайд на екран"=>"/show",
            "скрыть слайд" or "сховати слайд" or "скрой слайд" or "убери слайд с экрана" or "скрой вывод" or "сховай слайд" or "прибери слайд з екрана"=>"/hide",
            "слайд вперед" or "слайд уперед" or "следующий слайд" or "наступний слайд" or "покажи следующий слайд" or "покажи наступний слайд" or "переключи на следующий слайд" or "перемкни на наступний слайд"=>"/next",
            "слайд назад" or "предыдущий слайд" or "попередній слайд" or "покажи предыдущий слайд" or "покажи попередній слайд" or "верни предыдущий слайд" or "поверни попередній слайд"=>"/prev",
            "выведи видео на экран" or "покажи видео на проекторе" or "виведи відео на екран" or "покажи відео на проекторі"=>"/video show",
            _=>null};
        if(cmd!=null)return (cmd,target);
        var open=Regex.Match(s,@"^(?:открой|відкрий) (?:песню|пісню|презентацию|презентацію) (?:номер |№ ?)?([1-9]\d{0,4})(?: из очереди| з черги)?$");
        if(open.Success)return ("/open "+open.Groups[1].Value,target);
        var media=Regex.Match(s,@"^(включи|увімкни|запусти|продолжи|продовж|останови|зупини|приостанови|призупини|поставь|постав) (музыку|музику|видео|відео)( на паузу)?$");
        if(media.Success)
        {
            string verb=media.Groups[1].Value;
            if((verb is "поставь" or "постав")!=media.Groups[3].Success)return null;
            string player=media.Groups[2].Value.StartsWith("му")?"/music ":"/video ";
            return (player+(verb switch{
                "останови" or "зупини"=>"stop",
                "поставь" or "постав" or "приостанови" or "призупини"=>"pause",
                _=>"play"}),target);
        }
        var find=Regex.Match(s,@"^(?:найди стих|найди в библии|знайди вірш|знайди в біблії) (.+)$");
        if(find.Success)return ("/find "+find.Groups[1].Value,target);
        var verse=Regex.Match(s,@"^(?:выведи|виведи|покажи) (?:на экран |на екран )?(?:стих |вірш )?([1-3]? ?\p{L}[\p{L}.'-]{0,25} ?[1-9]\d{0,2}:\d{1,3})(?: на экран| на екран)?$");
        return verse.Success?("/verse "+verse.Groups[1].Value,target):null;
    }
}
