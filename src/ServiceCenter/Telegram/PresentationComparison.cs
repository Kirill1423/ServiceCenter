// SPDX-License-Identifier: GPL-3.0-only
using System.IO;
using System.IO.Compression;
using System.Text.RegularExpressions;
using System.Xml;
using System.Xml.Linq;

namespace ServiceCenter.Telegram;

public sealed record SlideChange(int? LocalNumber,string Local,int? RemoteNumber,string Remote);
public sealed record PresentationComparison(bool Identical,int LocalCount,int RemoteCount,bool TextAvailable,IReadOnlyList<SlideChange> Changes)
{
    public static async Task<PresentationComparison> Compare(string local,string remote,string cache,CancellationToken token)
    {
        if(PresentationFiles.SameFile(local,remote))return new(true,0,0,false,[]);
        if(new[]{local,remote}.Any(p=>p.EndsWith(".pdf",StringComparison.OrdinalIgnoreCase)))return new(false,0,0,false,[]);
        async Task<string[]> Slides(string path)
        {
            token.ThrowIfCancellationRequested();
            if(path.EndsWith(".ppt",StringComparison.OrdinalIgnoreCase))
                path=await ImportService.ConvertPptAsync(path,cache).ConfigureAwait(false);
            return ReadSlides(path,token);
        }
        var a=await Slides(local).ConfigureAwait(false);
        var b=await Slides(remote).ConfigureAwait(false);
        if(!a.Any(t=>t.Length>0)||!b.Any(t=>t.Length>0))return new(false,a.Length,b.Length,false,[]);
        return new(false,a.Length,b.Length,true,Align(a,b,token));
    }

    public static string[] ReadSlides(string path,CancellationToken token=default)
    {
        using var zip=ZipFile.OpenRead(path);
        long left=64*1024*1024;
        XDocument Read(string part)
        {
            var entry=zip.GetEntry(part)??throw new InvalidDataException("В презентации отсутствует часть "+part);
            if(entry.Length>8*1024*1024||(left-=entry.Length)<0)throw new InvalidDataException("Слишком большой объём данных слайдов.");
            using var stream=entry.Open();
            using var reader=XmlReader.Create(stream,new XmlReaderSettings{DtdProcessing=DtdProcessing.Prohibit,XmlResolver=null,MaxCharactersInDocument=8*1024*1024});
            return XDocument.Load(reader,LoadOptions.PreserveWhitespace);
        }
        var links=Read("ppt/_rels/presentation.xml.rels").Root!.Elements()
            .Where(r=>((string?)r.Attribute("Type"))?.EndsWith("/slide")==true&&(string?)r.Attribute("TargetMode")!="External")
            .ToDictionary(r=>r.Attribute("Id")!.Value,r=>r.Attribute("Target")!.Value);
        var order=Read("ppt/presentation.xml").Root!.Elements().FirstOrDefault(e=>e.Name.LocalName=="sldIdLst");
        var texts=new List<string>();
        foreach(var id in order?.Elements().Where(e=>e.Name.LocalName=="sldId")??Enumerable.Empty<XElement>())
        {
            token.ThrowIfCancellationRequested();
            if(texts.Count>=2000)throw new InvalidDataException("Слишком много слайдов для сравнения.");
            string? relation=id.Attributes().FirstOrDefault(a=>a.Name.LocalName=="id"&&a.Name.Namespace!=XNamespace.None)?.Value;
            if(relation==null||!links.TryGetValue(relation,out var target))throw new InvalidDataException("Нарушен порядок слайдов презентации.");
            string part=new Uri(new Uri("https://package.invalid/ppt/presentation.xml"),target).AbsolutePath.TrimStart('/');
            var slide=Read(Uri.UnescapeDataString(part));
            var paragraphs=slide.Descendants().Where(e=>e.Name.LocalName=="p"&&e.Name.NamespaceName.Contains("drawingml"))
                .Select(p=>string.Concat(p.Descendants().Where(n=>n.Name.LocalName is "t" or "br").Select(n=>n.Name.LocalName=="br"?"\n":n.Value)).Trim())
                .Where(p=>p.Length>0);
            texts.Add(string.Join("\n",paragraphs));
        }
        if(texts.Count==0)throw new InvalidDataException("В презентации нет слайдов.");
        return texts.ToArray();
    }
    // Align matching slides so that an inserted chorus does not shift every later difference.
    public static IReadOnlyList<SlideChange> Align(string[] a,string[] b,CancellationToken token=default)
    {
        static string Key(string s)=>Regex.Replace(s.Normalize(),@"\s+"," ").Trim();
        var x=a.Select(Key).ToArray();var y=b.Select(Key).ToArray();
        var lengths=new int[x.Length+1,y.Length+1];
        for(int i=x.Length-1;i>=0;i--)
        {
            token.ThrowIfCancellationRequested();
            for(int j=y.Length-1;j>=0;j--)
                lengths[i,j]=x[i]==y[j]?1+lengths[i+1,j+1]:Math.Max(lengths[i+1,j],lengths[i,j+1]);
        }
        int l=0,r=0,startL=0,startR=0;
        var changes=new List<SlideChange>();
        void Flush()
        {
            while(startL<l||startR<r)
            {
                changes.Add(new(startL<l?startL+1:null,startL<l?a[startL]:"",startR<r?startR+1:null,startR<r?b[startR]:""));
                if(startL<l)startL++;
                if(startR<r)startR++;
            }
        }
        while(l<x.Length&&r<y.Length)
        {
            if(x[l]==y[r]){Flush();startL=++l;startR=++r;}
            else if(lengths[l+1,r]>=lengths[l,r+1])l++;
            else r++;
        }
        l=x.Length;r=y.Length;Flush();return changes;
    }
}
