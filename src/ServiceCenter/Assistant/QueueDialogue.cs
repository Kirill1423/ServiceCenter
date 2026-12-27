// SPDX-License-Identifier: GPL-3.0-only
using System.IO;
using System.Text.RegularExpressions;
using ServiceCenter.Assistant;

namespace ServiceCenter;

// Only a short-lived reference and the display titles cross the link.
internal sealed record QueuePage(Guid Ticket,int Start,int Count,string Text)
{
    internal static QueuePage? Read(string response)
    {
        var fields=response.Split('|',4);
        if(fields.Length!=4||!Guid.TryParseExact(fields[0],"N",out var ticket)
            ||!int.TryParse(fields[1],out int start)||start is <0 or >99999
            ||!int.TryParse(fields[2],out int count)||count is <1 or >10)return null;
        return new(ticket,start,count,fields[3]);
    }
    internal static int Choice(string reply)
    {
        var match=Regex.Match(reply.Trim().TrimEnd('.','!').ToLowerInvariant(),
            @"^(?:(?:открой|відкрий|/open) )?(?:песню |пісню )?([\p{L}'’\d]+)(?: песню| пісню)?$");
        return match.Success?PhonePhrases.Position(match.Groups[1].Value.Replace('’','\'').Replace('ё','е')):0;
    }
    internal string Select(int number)
    {
        if(number>10)number-=Start;
        return number>0&&number<=Count?$"{Ticket:N} {number}":"";
    }
}

public sealed partial class MainWindow
{
    sealed record QueueTicket(long Until,long Epoch,string[] Files,int[] Positions);
    readonly Dictionary<Guid,QueueTicket> queueTickets=[];
    string ListForChoice(string arg)
    {
        string[] files=state.SongQueue.ToArray();
        bool search=arg.StartsWith("?",StringComparison.Ordinal);
        int[] hits=search?SongCommands.Matches(files,Telegram.PresentationFiles.Key(arg[1..]+".pptx")):Enumerable.Range(0,files.Length).ToArray();
        if(hits.Length==0)return T("В очереди нет совпадений.","У черзі немає збігів.");
        int pages=(hits.Length+9)/10;
        int page=!search&&int.TryParse(arg,out int n)?Math.Clamp(n,1,pages):1;
        int start=(page-1)*10;
        int[] positions=hits.Skip(start).Take(10).ToArray();
        long now=Environment.TickCount64;
        foreach(var old in queueTickets.Where(x=>x.Value.Until<now).Select(x=>x.Key).ToArray())queueTickets.Remove(old);
        if(queueTickets.Count>=32)queueTickets.Remove(queueTickets.MinBy(x=>x.Value.Until).Key);
        var key=Guid.NewGuid();
        queueTickets[key]=new(now+60000,phoneEpoch,files,positions);
        var title=search?T("Найдено","Знайдено")+" · "+hits.Length:$"{page}/{pages} · /queue";
        return $"{key:N}|{start}|{positions.Length}|"+title+"\n"+
            string.Join("\n",positions.Select((i,j)=>$"{start+j+1}. {Path.GetFileNameWithoutExtension(files[i])}"));
    }
    bool ResolveChoice(string arg,out int index)
    {
        index=0;
        var fields=arg.Split(' ');
        if(fields.Length!=2||!Guid.TryParseExact(fields[0],"N",out var key)||!queueTickets.Remove(key,out var ticket)
            ||ticket.Until<Environment.TickCount64||ticket.Epoch!=phoneEpoch||!ticket.Files.SequenceEqual(state.SongQueue)
            ||!int.TryParse(fields[1],out int n)||n<1||n>ticket.Positions.Length)return false;
        index=ticket.Positions[n-1]+1;
        return true;
    }
}

public sealed partial class MainWindow
{
    JarvisBotSession.FollowUp? desktopRequest;
    string DesktopPreviewKey()=>state.OpenSong+"|"+previewSlide+"|"+state.BiblePreviewActive+"|"+journalSession;
    JarvisBotSession.FollowUp DesktopSnapshot()=>new("",null,Environment.TickCount64+60000,phoneEpoch,
        state.SongQueue.ToArray(),DesktopPreviewKey());
    bool DesktopCurrent(JarvisBotSession.FollowUp request)=>ServiceRunning&&state.ComparisonPrimary&&
        request.Current(phoneEpoch,state.SongQueue,DesktopPreviewKey());

    async Task DesktopList(PhoneTarget target,string arg,CancellationToken ct)
    {
        var snapshot=DesktopSnapshot();
        var response=await RoutePhone(target,PhoneAction.SelectionList,arg,ct);
        if(QueuePage.Read(response) is not {} page){Bubble(response);return;}
        if(!DesktopCurrent(snapshot)){Bubble(T("Повторите запрос.","Повторіть запит."));return;}
        desktopRequest=snapshot with{Target=target,Remote=page};
        Bubble((target==PhoneTarget.Primary?T("Зал","Зала"):T("Трансляция","Трансляція"))+" · "+page.Text+
            T("\nОтветьте «Открой вторую» или укажите номер.","\nДайте відповідь «Відкрий другу» або вкажіть номер."));
    }

    async Task<bool> DesktopReply(string text,CancellationToken ct)
    {
        if(desktopRequest is not {} pending)return false;
        desktopRequest=null;
        var reply=text.ToLowerInvariant().TrimEnd('.','!');
        if(reply is "отмена" or "отмени" or "скасуй" or "скасувати")
        {Bubble(T("Отменено.","Скасовано."));return true;}
        int n=QueuePage.Choice(reply);
        var target=PhonePhrases.Destination(reply);
        bool confirm=reply is "выполни" or "виконай";
        if(pending.Remote!=null?n==0:!confirm&&target==null)return false;
        if(!DesktopCurrent(pending)){Bubble(T("Выбор устарел.","Вибір застарів."));return true;}
        if(pending.Remote is {} page)
        {
            string selection=page.Select(n);
            if(selection==""){Bubble(T("Нет такого варианта.","Немає такого варіанта."));return true;}
            Bubble(await RoutePhone(pending.Target!.Value,PhoneAction.SelectionOpen,selection,ct));
            return true;
        }
        if(target!=null||pending.Target==null)
        {
            desktopRequest=pending with{Target=target};
            Bubble(target==null?T("Укажите ПК.","Укажіть ПК."):text+" · "+JarvisBotSession.Describe(pending.Command,state.Language=="uk")+T(" — ответьте «Выполни»."," — дайте відповідь «Виконай»."));
            return true;
        }
        string[] parts=pending.Command.Split(' ',2);
        if(PhonePhrases.ActionFor(parts[0]) is {} action)
        {
            string arg=parts.Length==2?parts[1]:"";
            if(action==PhoneAction.Queue&&pending.Target!=PhoneTarget.Both)await DesktopList(pending.Target.Value,arg,ct);
            else Bubble(await RoutePhone(pending.Target.Value,action,arg,ct));
        }
        return true;
    }

    async Task<bool> DesktopSuggestion(string query,CancellationToken ct)
    {
        if(!ServiceRunning||!state.ComparisonPrimary||!JarvisBotSession.PossibleInstruction(query)
            ||!Regex.IsMatch(query,@"(?i)\b(зал[еу]?|залі|трансляц\p{L}*|компьютер\p{L}*|комп.ютер\p{L}*|пк)\b"))return false;
        var snapshot=DesktopSnapshot();
        string raw=await AskModel(JarvisBotSession.Interpretation(query),ct);
        ct.ThrowIfCancellationRequested();
        if(!JarvisBotSession.Suggestion(raw,out var command,out var target))return false;
        if(!DesktopCurrent(snapshot)){Bubble(T("Повторите запрос.","Повторіть запит."));return true;}
        desktopRequest=snapshot with{Command=command,Target=target,Proposal=true};
        string where=target switch{PhoneTarget.Primary=>T("Зал","Зала"),PhoneTarget.Secondary=>T("Трансляция","Трансляція"),
            PhoneTarget.Both=>T("Оба ПК","Обидва ПК"),_=>T("Укажите ПК","Укажіть ПК")};
        Bubble(where+" · "+JarvisBotSession.Describe(command,state.Language=="uk")+T(" — ответьте «Выполни» или «Отмена»."," — дайте відповідь «Виконай» або «Скасувати»."));
        return true;
    }
}
