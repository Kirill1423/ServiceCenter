// SPDX-License-Identifier: GPL-3.0-only
using System.IO;
using System.Text.RegularExpressions;
using ServiceCenter.Telegram;

namespace ServiceCenter.Comparison;

// Word offsets always refer to the two original decks, including when only some changes are applied.
internal sealed class LyricAlignment
{
    internal readonly record struct Word(string Text,int Slide,int Line);
    internal readonly record struct Gap(int A,int B,int C,int D)
    {
        internal int Expected=>B-A;
        internal int Actual=>D-C;
    }
    internal readonly Word[] Primary,Local;
    internal readonly List<Gap> Gaps=[];
    internal readonly List<SlideChange> Changes=[];
    internal readonly List<(int First,int Last)> Ends=[];
    internal readonly Dictionary<int,SortedSet<int>> Matching=[];
    static Word[] Words(string[] slides,CancellationToken token)
    {
        var list=new List<Word>();
        for(int s=0;s<slides.Length;s++)
        {
            token.ThrowIfCancellationRequested();
            int line=0;
            foreach(string row in SongText.Lines(slides[s]))
            {
                foreach(Match m in Regex.Matches(row.Normalize(),@"\S+"))list.Add(new(m.Value,s,line));
                line++;
            }
        }
        return list.ToArray();
    }
    internal static bool Boundary(Word[] words,int offset)=>offset==0||offset==words.Length||words[offset-1].Slide!=words[offset].Slide;
    internal static bool LineBreak(Word[] words,int offset)=>Boundary(words,offset)||words[offset-1].Line!=words[offset].Line;
    internal static string Join(IEnumerable<Word> slice)=>string.Join('\n',slice.ChunkByLine());
    internal LyricAlignment(string[] a,string[] b,CancellationToken token)
    {
        Primary=Words(a,token);Local=Words(b,token);
        int p=0,q=0;
        void Match(int i,int j)
        {
            if(i>p||j>q)GapAt(new(p,i,q,j));
            int x=Primary[i].Slide+1;
            if(!Matching.TryGetValue(x,out var ys))Matching.Add(x,ys=[]);
            ys.Add(Local[j].Slide+1);
            p=i+1;q=j+1;
        }
        void Align(int start,int end,int other,int limit,int depth)
        {
            token.ThrowIfCancellationRequested();
            while(start<end&&other<limit&&Primary[start].Text==Local[other].Text)Match(start++,other++);
            int tail=0;
            while(start<end&&other<limit&&Primary[end-1].Text==Local[limit-1].Text){end--;limit--;tail++;}
            int n=end-start,m=limit-other;
            if(n>0&&m>0)
            {
                if((long)(n+1)*(m+1)<=4_000_000)
                {
                    var lengths=new int[n+1,m+1];
                    for(int i=n-1;i>=0;i--)
                    {
                        token.ThrowIfCancellationRequested();
                        for(int j=m-1;j>=0;j--)
                            lengths[i,j]=Primary[start+i].Text==Local[other+j].Text?1+lengths[i+1,j+1]:
                                Math.Max(lengths[i+1,j],lengths[i,j+1]);
                    }
                    for(int i=0,j=0;i<n&&j<m;)
                        if(Primary[start+i].Text==Local[other+j].Text)Match(start+i++,other+j++);
                        else if(lengths[i+1,j]>=lengths[i,j+1])i++;else j++;
                }
                else if(depth<16)
                {
                    // A shared phrase near the middle bounds memory on very long songs.
                    var anchors=new Dictionary<(string,string,string),int>();
                    for(int j=other;j+2<limit;j++)
                    {
                        var key=(Local[j].Text,Local[j+1].Text,Local[j+2].Text);
                        if(!anchors.TryGetValue(key,out var previous)||Math.Abs(j-other-m/2)<Math.Abs(previous-other-m/2))anchors[key]=j;
                    }
                    int left=-1,right=-1,score=int.MaxValue;
                    for(int i=start;i+2<end;i++)
                    {
                        if(!anchors.TryGetValue((Primary[i].Text,Primary[i+1].Text,Primary[i+2].Text),out var j))continue;
                        int distance=Math.Abs(i-start-n/2)+Math.Abs(j-other-m/2);
                        if(distance<score){score=distance;left=i;right=j;}
                    }
                    if(left>=0)
                    {
                        Align(start,left,other,right,depth+1);
                        for(int i=0;i<3;i++)Match(left+i,right+i);
                        Align(left+3,end,right+3,limit,depth+1);
                    }
                }
            }
            for(int k=0;k<tail;k++)Match(end+k,limit+k);
        }
        Align(0,Primary.Length,0,Local.Length,0);
        if(p<Primary.Length||q<Local.Length)GapAt(new(p,Primary.Length,q,Local.Length));
    }
    void GapAt(Gap gap)
    {
        if(Gaps.Count>=4000)throw new InvalidDataException("Слишком много различий / Забагато розбіжностей");
        Gaps.Add(gap);
        static (int? Start,int End,string Text) Range(Word[] w,int from,int to,Word[] other,int first,int last)
        {
            if(from==to&&Boundary(w,from)&&Boundary(other,first)&&Boundary(other,last))return (null,0,"");
            if(w.Length==0)return (null,0,"");
            int start=from==w.Length?w.Length-1:from;
            int stop=Math.Max(start,to-1);
            if(from==to&&from>0&&!LineBreak(other,first)&&LineBreak(other,last))start=stop=from-1;
            int s=w[start].Slide,e=w[stop].Slide;
            // Keep surrounding words for identification, even on the side with no matching text.
            while(start>0&&start>from-16&&w[start-1].Slide==s)start--;
            while(stop+1<w.Length&&stop<to+15&&w[stop+1].Slide==e)stop++;
            return (s+1,e+1,Join(w[start..(stop+1)]));
        }
        var x=Range(Primary,gap.A,gap.B,Local,gap.C,gap.D);
        var y=Range(Local,gap.C,gap.D,Primary,gap.A,gap.B);
        Changes.Add(new(x.Start,x.Text,y.Start,y.Text));Ends.Add((x.End,y.End));
    }
}
internal static class LyricLines
{
    internal static IEnumerable<string> ChunkByLine(this IEnumerable<LyricAlignment.Word> words)
    {
        List<string> line=[];
        int slide=-1,row=-1;
        foreach(var word in words)
        {
            if(line.Count>0&&(slide!=word.Slide||row!=word.Line))
            {
                yield return string.Join(' ',line);
                line.Clear();
            }
            line.Add(word.Text);slide=word.Slide;row=word.Line;
        }
        if(line.Count>0)yield return string.Join(' ',line);
    }
}
