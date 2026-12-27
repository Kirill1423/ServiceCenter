// SPDX-License-Identifier: GPL-3.0-only
using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using ServiceCenter.Assistant;
using ServiceCenter.Comparison;
using ServiceCenter.Telegram;

namespace ServiceCenter;

internal static class SongCommands
{
    internal static int Section(string[] lines,bool chorus,int number)
    {
        if(number<1)return -1;
        var matches=new List<int>();
        var unnamed=new List<int>();bool numbered=false;
        for(int i=0;i<lines.Length;i++)
        {
            string header=lines[i].Trim().Split('\n',2)[0].Trim().Trim('[',']','(',')').ToLowerInvariant();
            var tag=Regex.Match(header,@"^(?:(?<n>[0-9]{1,2})[.)]?\s*)?(?<part>куплет|припев|приспів|verse|chorus)(?:\s*№?\s*(?<k>[0-9]{1,2}))?(?:$|[.:)](?:\s.*)?$)");
            if(tag.Success)
            {
                if(chorus!=(tag.Groups["part"].Value is "припев" or "приспів" or "chorus"))continue;
                var digits=tag.Groups["n"].Value+tag.Groups["k"].Value;
                if(digits=="")unnamed.Add(i);
                else {numbered=true;if(int.Parse(digits)==number)matches.Add(i);}
            }
            else if(!chorus&&Regex.Match(header,@"^(\d{1,2})[.)]\s+\p{L}") is {Success:true} start)
            {numbered=true;if(int.TryParse(start.Groups[1].Value,out int k)&&k==number)matches.Add(i);}
        }
        if(matches.Count>0)return matches.Count==1?matches[0]:-1;
        return !numbered&&number<=unnamed.Count?unnamed[number-1]:-1;
    }

    // Repeated text is evidence for an operator hint only. Never project it automatically.
    internal static int Suggest(string[] lines,bool chorus,int number)
    {
        if(number<1)return -1;
        var keys=lines.Select(s=>Regex.Replace(s.Trim().ToLowerInvariant(),@"\s+"," ")).ToArray();
        var repeats=Enumerable.Range(0,keys.Length).Where(i=>keys[i].Any(char.IsLetter))
            .GroupBy(i=>keys[i]).Where(g=>g.Count()>1).ToArray();
        if(repeats.Length!=1)return -1;
        int[] positions=repeats[0].ToArray();
        if(positions.Zip(positions.Skip(1)).Any(p=>p.Second-p.First<2))return -1;
        if(chorus)return number<=positions.Length?positions[number-1]:-1;
        if(number<2||number>positions.Length)return -1;
        int index=positions[number-2]+1;
        return keys[index].Any(char.IsLetter)?index:-1;
    }

    // Same presentation text can be split over different numbers of slides.
    internal static string Fingerprint(SharedSong song)
    {
        if(song.Issue!=""||!song.Slides.Any(x=>x.Any(char.IsLetter)))return "";
        string content=SongComparison.Normalize(string.Join(" ",song.Slides)).ToLowerInvariant();
        return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(content)));
    }
    internal static int[] Matches(IEnumerable<string> queue,string key,bool exact=false)
    {
        if(key.Length==0)return [];
        return queue.Select((p,i)=>(key:PresentationFiles.Key(p),i))
            .Where(x=>exact?x.key==key:x.key.Contains(key,StringComparison.OrdinalIgnoreCase)).Select(x=>x.i).ToArray();
    }
}

public sealed partial class MainWindow
{
    async Task<bool> DesktopPhrase(string text,CancellationToken ct)
    {
        if(PhonePhrases.Parse(text) is not {} phrase)return false;
        string[] parts=phrase.Command.Split(' ',2);
        var arg=parts.Length>1?parts[1]:"";
        if(phrase.Target is PhoneTarget.Primary or PhoneTarget.Secondary&&parts[0] is "/queue" or "/songs")
        {
            await DesktopList(phrase.Target.Value,parts[0]=="/songs"?"?"+arg:arg,ct);
            return true;
        }
        var action=PhonePhrases.ActionFor(parts[0]);
        if(action==null)return false;
        // Existing desktop navigation is preview-only unless the operator requests projection.
        if(action==PhoneAction.Slide&&phrase.Target==null&&
            !Regex.IsMatch(text,@"(?i)^(покажи|выведи|виведи) "))return false;
        if(phrase.Target is {} target)
        {
            if(!state.ComparisonPrimary||!ServiceRunning)
                Bubble(T("Для адресной команды откройте служение на основном ПК.","Для адресної команди відкрийте служіння на основному ПК."));
            else Bubble(await RoutePhone(target,action.Value,arg,ct));
            return true;
        }
        if(action is PhoneAction.Stanza or PhoneAction.Chorus or PhoneAction.Slide)
            Bubble(await SongSection(parts[0],arg,ct,true));
        else if(action==PhoneAction.StopBackground)
        {
            StopMusic();if(videoScreen!=null)HideVideo();output?.Clear();
            Bubble(T("Музыка остановлена","Музику зупинено")+" · "+OutputLabel());
        }
        else if(action==PhoneAction.Open&&int.TryParse(arg,out int index))
            await ExecuteJarvis([new("openIndex",Number:index)],ct);
        else return false;
        return true;
    }

    async Task<string> SongSection(string command,string arg,CancellationToken ct,bool local=false)
    {
        var doc=presenterDocument;
        if(doc==null||state.BiblePreviewActive||videoScreen!=null||presenterOpenCancel!=null||
            !int.TryParse(arg,out int number)||number<1)
            return T("Откройте песню в докладчике.","Відкрийте пісню в доповідачі.");
        int slide=number-1,hint=-1;
        if(command!="/slide")
        {
            var lines=doc.SongLines;
            if(lines==null&&SongComparison.Supported(doc.SourcePath))
                lines=(await Task.Run(()=>SongComparison.Read(doc.SourcePath,Path.Combine(store.DirectoryPath,"presentation-cache"),ct),ct)).Song.Slides;
            slide=lines?.Length==doc.Slides.Count?SongCommands.Section(lines,command=="/chorus",number):-1;
            if(slide<0&&lines?.Length==doc.Slides.Count)hint=SongCommands.Suggest(lines,command=="/chorus",number);
        }
        ct.ThrowIfCancellationRequested();
        if(doc!=presenterDocument||presenterOpenCancel!=null||closingWindow||videoScreen!=null||
            (!local&&(!ServiceRunning||state.PhoneLocked)))
            return T("Показ отменён.","Показ скасовано.");
        if(hint>=0)return T($"Возможно, это слайд {hint+1}. Проверьте и напишите «Покажи слайд {hint+1}».",
            $"Можливо, це слайд {hint+1}. Перевірте та напишіть «Покажи слайд {hint+1}».");
        if(slide<0||slide>=doc.Slides.Count)
            return T("Не могу определить начало. Укажите номер, например «Покажи слайд 3».",
                "Не можу визначити початок. Укажіть номер, наприклад «Покажи слайд 3».");
        previewSlide=slide;UpdatePresenterSlide();
        if(local){SendToOutput();return OutputLabel();}
        return TryPhone(PhoneAction.Show);
    }

    async Task<string> MatchingSong(string path,CancellationToken ct)
    {
        var cache=Path.Combine(store.DirectoryPath,"presentation-cache");
        var local=await Task.Run(()=>SongComparison.Read(path,cache,ct),ct);
        return SongCommands.Fingerprint(local.Song);
    }

    async Task<string> OpenPair(string arg,CancellationToken ct)
    {
        if(state.PhoneLocked)return GuardLabel;
        if(!int.TryParse(arg,out int index)||index<1||index>state.SongQueue.Count)
            return T("Проверьте номер в /queue.","Перевірте номер у /queue.");
        string path=state.SongQueue[index-1];
        string key=PresentationFiles.Key(path);
        using var limit=CancellationTokenSource.CreateLinkedTokenSource(ct);
        limit.CancelAfter(19000);
        long epoch=phoneEpoch;
        string fingerprint;
        try{fingerprint=await MatchingSong(path,limit.Token);}
        catch(Exception){fingerprint="";}
        if(fingerprint==""||key.Length is 0 or >90||epoch!=phoneEpoch||!ServiceRunning||state.PhoneLocked||
            state.SongQueue.ElementAtOrDefault(index-1)!=path)
            return T("Не удалось проверить песню. Выберите версии отдельно.","Не вдалося перевірити пісню. Виберіть версії окремо.");
        var peer=await RemotePhone(PhoneAction.MatchedOpen,fingerprint+" "+key,ct);
        if(!peer.StartsWith("matched:",StringComparison.Ordinal))
            return T("Не открыто на основном ПК. Второй ПК · ","Не відкрито на основному ПК. Другий ПК · ")+peer;
        string here=epoch==phoneEpoch&&state.SongQueue.ElementAtOrDefault(index-1)==path
            ?await PhoneWork(PhoneAction.Open,arg,ct):T("Действие отменено","Дію скасовано");
        return T("Основной ПК · ","Основний ПК · ")+here+"\n\n"+T("Второй ПК · ","Другий ПК · ")+peer[8..];
    }
}
