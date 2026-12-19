// SPDX-License-Identifier: GPL-3.0-only
using System.IO;
using System.Text;
using System.Xml.Linq;

namespace ServiceCenter.Comparison;

internal static class SlideText
{
    static bool Drawing(XElement e)=>e.Name.NamespaceName.Contains("drawingml");
    static string Line(IEnumerable<XElement> nodes)=>string.Concat(nodes.Select(e=>e.Value));
    static List<List<XElement>> Lines(XDocument slide)
    {
        var lines=new List<List<XElement>>();
        foreach(var p in slide.Descendants().Where(e=>e.Name.LocalName=="p"&&Drawing(e)))
        {
            var line=new List<XElement>();
            void Flush(){if(!string.IsNullOrWhiteSpace(Line(line)))lines.Add(line);line=[];}
            foreach(var part in p.Descendants().Where(Drawing))
            {
                if(part.Name.LocalName=="br")Flush();
                if(part.Name.LocalName=="t")line.Add(part);
            }
            Flush();
        }
        return lines;
    }
    public static void Write(XDocument slide,string desired)
    {
        var lines=Lines(slide);
        string normalized=SongComparison.Normalize(desired);
        if(lines.Count==0&&normalized.Length>0)throw new InvalidDataException("Нет текстового блока для исправления / Немає текстового блока для виправлення.");
        if(lines.SelectMany(l=>l).Any(n=>n.Parent?.Name.LocalName!="r"))
            throw new InvalidDataException("На слайде есть динамические поля / На слайді є динамічні поля.");
        var words=normalized.Split(' ',StringSplitOptions.RemoveEmptyEntries);
        var intended=SongText.Lines(desired);
        if(intended.Length==lines.Count)
        {
            for(int i=0;i<lines.Count;i++)
                if(SongComparison.Normalize(Line(lines[i]))!=SongComparison.Normalize(intended[i]))RewriteLine(lines[i],intended[i]);
            return;
        }
        var original=lines.Select(line=>SongComparison.Normalize(Line(line)).Split(' ')).ToArray();
        int total=original.Sum(a=>a.Length);
        int start=0,prior=0;
        for(int i=0;i<lines.Count;i++)
        {
            prior+=original[i].Length;
            int end=words.Length;
            if(i+1<lines.Count)
            {
                // Keep the destination's line boundaries when neighbouring words survive an edit.
                int ideal=(int)Math.Round((double)prior*words.Length/total);
                int min=Math.Min(words.Length,start+1),max=Math.Max(min,words.Length-(lines.Count-i-1));
                end=Math.Clamp(ideal,min,max);
                int best=int.MaxValue;
                for(int j=Math.Max(min,end-6);j<=Math.Min(max,ideal+6);j++)
                {
                    int score=Math.Abs(j-ideal)*2;
                    if(j>0&&words[j-1]==original[i][^1])score-=8;
                    if(j<words.Length&&words[j]==original[i+1][0])score-=8;
                    if(score<best){best=score;end=j;}
                }
            }
            string replacement=string.Join(' ',words[start..end]);
            if(SongComparison.Normalize(Line(lines[i]))!=replacement)RewriteLine(lines[i],replacement);
            start=end;
        }
    }
    // Work in Unicode scalars. The reference decks can store a separate styled run per letter.
    // Keep unchanged characters in their own runs and distribute only the edited span.
    static void RewriteLine(List<XElement> runs,string replacement)
    {
        var before=new List<Rune>();var owners=new List<int>();
        for(int i=0;i<runs.Count;i++)
            foreach(var ch in runs[i].Value.EnumerateRunes()){before.Add(ch);owners.Add(i);}
        var after=replacement.EnumerateRunes().ToArray();
        var output=runs.Select(_=>new StringBuilder()).ToArray();
        int left=0,right=0;
        while(left<Math.Min(before.Count,after.Length)&&before[left]==after[left])left++;
        while(right<Math.Min(before.Count,after.Length)-left&&before[^(1+right)]==after[^(1+right)])right++;
        int oldSpan=before.Count-left-right,newSpan=after.Length-left-right;
        for(int k=0;k<after.Length;k++)
        {
            int pos=k<left?k:k>=after.Length-right?before.Count-(after.Length-k):
                oldSpan==0?Math.Max(0,left-1):left+(int)((long)(k-left)*oldSpan/newSpan);
            output[owners[pos]].Append(after[k].ToString());
        }
        for(int i=0;i<runs.Count;i++){string s=output[i].ToString();if(runs[i].Value!=s)runs[i].Value=s;}
    }
}
