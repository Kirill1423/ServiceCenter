// SPDX-License-Identifier: GPL-3.0-only
using System.Text.RegularExpressions;

namespace ServiceCenter.Assistant;

internal static class JarvisContext
{
    // Pair by question ID, not adjacency. Two operators may be writing to one timeline.
    internal static IEnumerable<(string Question,string Reply)> Pairs(JournalPage page,Guid thread)
    {
        if(thread==Guid.Empty)yield break;
        var questions=new Dictionary<Guid,string>();
        foreach(var line in page.Messages)
        {
            if(line.Thread!=thread||!line.Dialogue||line.Text.Length>1000)continue;
            if(line.Mine)questions[line.Id]=line.Text;
            else if(questions.Remove(line.ReplyTo,out string? question))yield return (question,line.Text);
        }
    }

    static IEnumerable<string> Keywords(string text)=>Regex.Matches(text.ToLowerInvariant(),@"[\p{L}\p{Nd}]{3,}")
        .Select(m=>m.Value).Distinct();
    internal static string Notes(IEnumerable<string> source,string question,int limit)
    {
        var keywords=Keywords(question).ToHashSet();
        var notes=source.Reverse().Select(x=>x.Trim()).Where(x=>x.Length>0)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .OrderByDescending(x=>Keywords(x).Count(keywords.Contains));
        var result=new List<string>();
        foreach(string note in notes)
        {
            if(note.Length>limit)continue;
            result.Add(note);limit-=note.Length+1;
        }
        return string.Join("\n",result);
    }
    internal static List<Turn> SelectTurns(List<Turn> history,string query)
    {
        var context=history.TakeLast(6).ToList();
        while(context.Sum(x=>x.content.Length)>4400)context.RemoveRange(0,2);
        // Add one older relevant pair, never a lone answer or an unfinished request.
        var keys=Keywords(query).Where(x=>x.Length>=4).ToHashSet();
        int budget=4400-context.Sum(x=>x.content.Length);
        int best=-1,score=0;
        for(int i=history.Count-context.Count-2;i>=0;i-=2)
        {
            var q=history[i].content;var a=history[i+1].content;
            if(q.Length+a.Length>budget)continue;
            int matches=Keywords(q+" "+a).Count(keys.Contains);
            if(matches>score){score=matches;best=i;}
        }
        if(best>=0)context.InsertRange(0,history.GetRange(best,2));
        return context;
    }
}
