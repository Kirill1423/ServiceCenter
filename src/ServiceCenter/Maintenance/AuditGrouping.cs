// SPDX-License-Identifier: GPL-3.0-only
using System.IO;
using ServiceCenter.Comparison;
using ServiceCenter.Telegram;

namespace ServiceCenter.Maintenance;

internal static class AuditGrouping
{
    const Finding Duplicates=Finding.Exact|Finding.Aliases|Finding.SameText|Finding.DifferentLayout|Finding.Versions;
    internal static List<AuditGroup> Build(List<Inspection> files,CancellationToken token)
    {
        var parent=Enumerable.Range(0,files.Count).ToArray();
        int Root(int i)
        {
            while(parent[i]!=i){parent[i]=parent[parent[i]];i=parent[i];}
            return i;
        }
        void Link(int i,int j,Finding flag)
        {
            int a=Root(i),b=Root(j);
            if(a!=b)parent[Math.Max(a,b)]=Math.Min(a,b);
            files[i].Flags|=flag;files[j].Flags|=flag;
        }
        var bytes=new Dictionary<string,int>();
        var lyrics=new Dictionary<string,int>();
        var titles=new Dictionary<string,int>();
        var texts=new string[files.Count];
        var aliases=new string[files.Count];
        var unique=new List<int>();
        for(int i=0;i<files.Count;i++)
        {
            token.ThrowIfCancellationRequested();
            var row=files[i];row.Flags&=~Duplicates;
            if(row.Hash!="")
            {
                if(bytes.TryGetValue(row.Hash,out int match))Link(match,i,Finding.Exact);
                else bytes[row.Hash]=i;
            }
            if(row.Deck==null)continue;
            var body=SongComparison.Normalize(string.Join(" ",row.Deck.Slides));
            if(body.Length==0)continue;
            texts[i]=body;
            string key=aliases[i]=PresentationFiles.Key(row.Name);
            if(lyrics.TryGetValue(body,out int copy))
            {
                Finding match=Finding.None;
                if(aliases[copy]!=key)match|=Finding.Aliases;
                if(files[copy].Hash!=row.Hash)match|=Finding.SameText;
                if(files[copy].Deck!.Layout!=row.Deck.Layout)match|=Finding.DifferentLayout;
                Link(copy,i,match);
            }
            else {lyrics[body]=i;unique.Add(i);}
            row.LyricsId=lyrics[body];
            if(key!=""&&key.Any(char.IsLetter))
            {
                if(titles.TryGetValue(key,out int other)&&texts[other]!=body)Link(other,i,Finding.Versions);
                else titles.TryAdd(key,i);
            }
        }
        // Index distinct three-word phrases once per unique text. Very common phrases
        // are deliberately not used as seeds, so a shared chorus cannot join a whole library.
        var index=new Dictionary<string,List<int>>(StringComparer.Ordinal);
        var phrases=new Dictionary<int,HashSet<string>>();
        foreach(int i in unique)
        {
            token.ThrowIfCancellationRequested();
            var words=LibraryService.Normalize(texts[i]).Split(' ',StringSplitOptions.RemoveEmptyEntries);
            if(words.Length<8)continue;
            var keys=new HashSet<string>(StringComparer.Ordinal);
            for(int k=0;k+2<words.Length;k++)keys.Add(words[k]+" "+words[k+1]+" "+words[k+2]);
            if(keys.Count<5)continue;
            phrases[i]=keys;
            foreach(string phrase in keys)
            {
                if(!index.TryGetValue(phrase,out var list))index[phrase]=list=[];
                if(list.Count<=96)list.Add(i);
            }
        }
        foreach(var (i,keys) in phrases)
        {
            token.ThrowIfCancellationRequested();
            var votes=new Dictionary<int,int>();
            foreach(string key in keys)
            {
                var list=index[key];if(list.Count>96)continue;
                foreach(int j in list)
                    if(j<i)votes[j]=votes.GetValueOrDefault(j)+1;
            }
            foreach(var (j,hits) in votes)
            {
                if(hits<2||Root(i)==Root(j))continue;
                var other=phrases[j];
                if(2.0*Math.Min(keys.Count,other.Count)<.72*(keys.Count+other.Count))continue;
                int common=keys.Count(other.Contains);
                if(2.0*common>=.72*(keys.Count+other.Count))Link(i,j,Finding.Versions);
            }
        }
        return Enumerable.Range(0,files.Count).GroupBy(Root)
            .Select(g=>g.Select(i=>files[i]).OrderByDescending(f=>f.Preferred).ThenBy(f=>f.Name,StringComparer.CurrentCultureIgnoreCase).ToArray())
            .Select(group=>new AuditGroup(group,group.Aggregate(Finding.None,(flags,f)=>flags|f.Flags)))
            .Where(g=>g.Flags!=Finding.None)
            .OrderByDescending(g=>g.Files.Length>1).ThenBy(g=>g.Files[0].Name,StringComparer.CurrentCultureIgnoreCase).ToList();
    }
}
