// SPDX-License-Identifier: GPL-3.0-only
using System.Text.RegularExpressions;

namespace ServiceCenter.Assistant;

public enum SermonMatch { Reference,Continuation,Quote,Approximate }
public sealed record SermonSuggestion(SermonMatch Kind,VerseHint[] Choices);
public static partial class VerseHints
{
    static readonly Regex Follow=new(@"(?:^| )(?:(?<next>следующий стих|наступний вірш)|(?:стих|вірш) (?<number>\d{1,3})|(?<number>\d{1,3}) (?:стих|вірш))$",RegexOptions.CultureInvariant,TimeSpan.FromMilliseconds(80));

    public static SermonSuggestion? Suggest(BibleStore bible,string id,string speech,string previous="",VerseHint? context=null,CancellationToken token=default)
    {
        token.ThrowIfCancellationRequested();
        string current=BibleText.Normalize(speech);
        if(current.Length==0)return null;
        var tail=BibleText.Normalize(previous).Split(' ',StringSplitOptions.RemoveEmptyEntries).TakeLast(16).ToList();
        var fresh=current.Split(' ');
        for(int n=Math.Min(fresh.Length,tail.Count);n>0;n--)
            if(tail.TakeLast(n).SequenceEqual(fresh.Take(n))){tail.RemoveRange(tail.Count-n,n);break;}
        string merged=string.Join(' ',tail.Concat(fresh));
        var direct=Find(bible,id,current,token,true);
        if(direct!=null)return new(SermonMatch.Reference,[direct]);
        if(tail.Count>0)
        {
            string prefix=string.Join(' ',tail);
            string spoken=Spoken(merged);
            var latest=Place.Match(spoken);
            if(latest.Success&&latest.Index+latest.Length>Spoken(prefix).Length)
            {
                var joined=Find(bible,id,latest.Value,token,true);
                if(joined!=null)return new(SermonMatch.Reference,[joined]);
                return null;
            }
        }
        if(context?.Translation==id&&Follow.Match(Spoken(current)) is {Success:true} follow&&
            !Regex.IsMatch(Spoken(current),@"\d+ (?:глав\p{L}*|розділ\p{L}*) "))
        {
            var v=context.Verse;
            var found=follow.Groups["next"].Success?bible.AdjacentVerse(id,v,1):
                bible.Verse(id,v.Book,v.Chapter,int.Parse(follow.Groups["number"].Value));
            if(found!=null)return new(SermonMatch.Continuation,[Describe(found)]);
            return null;
        }
        var words=merged.Split(' ').TakeLast(24).ToArray();
        if(words.Length<5)return null;
        int old=Math.Max(0,words.Length-fresh.Length);
        var scores=new List<(BibleVerse Verse,int Score,bool Approx)>();
        foreach(var verse in bible.SermonCandidates(id,words,token))
        {
            token.ThrowIfCancellationRequested();
            var target=BibleText.Normalize(verse.Text).Split(' ',StringSplitOptions.RemoveEmptyEntries);
            var (score,approx)=Rank(words,target,old);
            if(score>0)scores.Add((verse,score,approx));
        }
        if(scores.Count==0)return null;
        var best=scores.OrderByDescending(x=>x.Score).First();
        var choices=scores.Where(x=>x.Score==best.Score).Take(4).ToArray();
        if(choices.Length>3)return null;
        return new(best.Approx?SermonMatch.Approximate:SermonMatch.Quote,choices.Select(x=>Describe(x.Verse)).ToArray());

        VerseHint Describe(BibleVerse v)
        {
            var name=bible.Books(id).First(b=>b.Key==v.Book).Name;
            return new(id,$"{name} {v.Chapter}:{v.Number}",v);
        }
    }

    // Require five consecutive words, or six aligned words with one recognition error.
    static (int Score,bool Approx) Rank(string[] words,string[] verse,int old)
    {
        int best=0;bool approximate=false;
        for(int i=0;i<=words.Length-5;i++)
        for(int j=0;j<=verse.Length-5;j++)
        {
            if(words[i]!=verse[j])continue;
            int run=0,letters=0;
            while(i+run<words.Length&&j+run<verse.Length&&words[i+run]==verse[j+run])
            {letters+=words[i+run].Length;run++;}
            Consider(run,i+run,letters,false);
            if(run>=2)
            {
                Gap(1,1);Gap(0,1);Gap(1,0);
            }
            void Gap(int skipSpeech,int skipVerse)
            {
                int a=i+run+skipSpeech,b=j+run+skipVerse,k=0,total=letters;
                while(a+k<words.Length&&b+k<verse.Length&&words[a+k]==verse[b+k]){total+=words[a+k].Length;k++;}
                if(k>=2)Consider(run+k,a+k,total,true);
            }
        }
        return (best,approximate);
        void Consider(int count,int end,int length,bool fuzzy)
        {
            if(end<=old||count<(fuzzy?6:5)||length<(fuzzy?21:14))return;
            int score=count*10+(fuzzy?0:6)-Math.Min(10,words.Length-end);
            if(score>best){best=score;approximate=fuzzy;}
        }
    }
}
