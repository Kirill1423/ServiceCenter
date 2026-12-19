// SPDX-License-Identifier: GPL-3.0-only
using System.IO;
using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;
using System.Xml;
using System.Xml.Linq;
using ServiceCenter.Telegram;

namespace ServiceCenter.Maintenance;

internal sealed record DeckFacts(string[] Slides,int[] Empty,string[] Fonts,string Layout);
internal static class DeckInspector
{
    const string Drawing="http://schemas.openxmlformats.org/drawingml/2006/main";
    static readonly XNamespace A=Drawing;
    static readonly XNamespace P="http://schemas.openxmlformats.org/presentationml/2006/main";
    static readonly XNamespace R="http://schemas.openxmlformats.org/officeDocument/2006/relationships";
    static string Resolve(string part,string target)
    {
        var path=new Uri(new Uri("https://package.invalid/"+part),target);
        if(path.Host!="package.invalid")throw new InvalidDataException();
        return Uri.UnescapeDataString(path.AbsolutePath).TrimStart('/');
    }
    internal static DeckFacts Read(string file,CancellationToken token)
    {
        var text=PresentationComparison.ReadSlides(file,token);
        if(text.Sum(t=>(long)t.Length)>1_000_000)throw new InvalidDataException("Слишком большой объём текста / Завеликий обсяг тексту");
        using var zip=ZipFile.OpenRead(file);
        var nodes=new Dictionary<string,XElement>();
        var links=new Dictionary<string,Dictionary<string,(string Type,string Part)>>();
        long available=96L<<20;
        XElement Xml(string path)
        {
            if(nodes.TryGetValue(path,out var known))return known;
            var entry=zip.GetEntry(path)??throw new InvalidDataException("Повреждена структура PPTX / Пошкоджено структуру PPTX");
            if(entry.Length>8*1024*1024||(available-=entry.Length)<0)throw new InvalidDataException("XML > 96 MB");
            using var stream=entry.Open();
            using var reader=XmlReader.Create(stream,new XmlReaderSettings{XmlResolver=null,DtdProcessing=DtdProcessing.Prohibit,MaxCharactersInDocument=8*1024*1024});
            return nodes[path]=XElement.Load(reader);
        }
        Dictionary<string,(string Type,string Part)> Links(string path)
        {
            if(links.TryGetValue(path,out var found))return found;
            int name=path.LastIndexOf('/')+1;
            var rels=path[..name]+"_rels/"+path[name..]+".rels";
            if(zip.GetEntry(rels)==null)return links[path]=[];
            return links[path]=Xml(rels).Elements().Where(e=>(string?)e.Attribute("TargetMode")!="External").ToDictionary(
                e=>e.Attribute("Id")!.Value,e=>(e.Attribute("Type")!.Value.Split('/').Last(),Resolve(path,e.Attribute("Target")!.Value)));
        }
        string? Child(string? path,string type)=>path==null?null:Links(path).Values.FirstOrDefault(x=>x.Type==type).Part;
        const string part="ppt/presentation.xml";
        var presentation=Xml(part);
        var order=presentation.Element(P+"sldIdLst")?.Elements(P+"sldId").ToArray()??throw new InvalidDataException("PPTX");
        if(order.Length!=text.Length)throw new InvalidDataException("PPTX");
        var fonts=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var empty=new List<int>();
        using var visual=IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        var hashed=new HashSet<string>();
        void Hash(string value)=>visual.AppendData(Encoding.UTF8.GetBytes(value));
        Hash(presentation.Element(P+"sldSz")?.ToString()??"");
        var buffer=new byte[65536];
        void Design(string path,XElement xml)
        {
            if(!hashed.Add(path))return;
            var copy=new XElement(xml);
            foreach(var t in copy.Descendants(A+"t"))t.Value="";
            copy.Descendants().Where(n=>n.Name.LocalName is "creationId" or "modId").Remove();
            copy.Element(P+"cSld")?.Attribute("name")?.Remove();
            Hash(copy.ToString(SaveOptions.DisableFormatting));
            foreach(var image in Links(path).Values.Where(v=>v.Type=="image"))
            {
                if(!hashed.Add(image.Part))continue;
                var entry=zip.GetEntry(image.Part)??throw new InvalidDataException("PPTX · "+image.Part);
                if(entry.Length>128L<<20){Hash(image.Part+entry.Length);continue;}
                using var stream=entry.Open();int count;
                while((count=stream.Read(buffer))!=0){token.ThrowIfCancellationRequested();visual.AppendData(buffer,0,count);}
            }
        }
        for(int i=0;i<order.Length;i++)
        {
            token.ThrowIfCancellationRequested();
            var name=Links(part)[order[i].Attribute(R+"id")!.Value].Part;
            var slide=Xml(name);
            if(slide.Name!=P+"sld"||slide.Element(P+"cSld")?.Element(P+"spTree")==null)throw new InvalidDataException("PPTX · "+(i+1));
            string? layout=Child(name,"slideLayout"),master=Child(layout,"slideMaster"),theme=Child(master,"theme");
            foreach(var path in new[]{name,layout,master,theme})if(path!=null)Design(path,Xml(path));
            var tree=slide.Element(P+"cSld")!.Element(P+"spTree")!;
            if(string.IsNullOrWhiteSpace(text[i])&&!VisibleGraphic(tree))empty.Add(i+1);
            var themeFonts=theme==null?null:Xml(theme).Descendants(A+"fontScheme").FirstOrDefault();
            foreach(var paragraph in tree.Descendants(A+"p"))
            {
                var shape=paragraph.Ancestors(P+"sp").FirstOrDefault();
                var ph=shape?.Descendants(P+"ph").FirstOrDefault();
                var layoutShape=layout==null||ph==null?null:Xml(layout).Descendants(P+"sp").FirstOrDefault(e=>
                    e.Descendants(P+"ph").Any(p=>(string?)p.Attribute("idx")== (string?)ph.Attribute("idx")));
                var type=(string?)ph?.Attribute("type")??(string?)layoutShape?.Descendants(P+"ph").FirstOrDefault()?.Attribute("type");
                var style=type is "title" or "ctrTitle"?"titleStyle":type is "body" or "subTitle" or "obj"?"bodyStyle":"otherStyle";
                var props=paragraph.Element(A+"pPr");
                int level=int.TryParse((string?)props?.Attribute("lvl"),out var val)?Math.Clamp(val,0,8)+1:1;
                XName lvl=A+("lvl"+level+"pPr");
                var inherited=new[]{props,paragraph.Parent?.Element(A+"lstStyle")?.Element(lvl),
                    layoutShape?.Element(P+"txBody")?.Element(A+"lstStyle")?.Element(lvl),
                    master==null?null:Xml(master).Element(P+"txStyles")?.Element(P+style)?.Element(lvl),
                    presentation.Element(P+"defaultTextStyle")?.Element(lvl)};
                foreach(var run in paragraph.Elements().Where(x=>x.Name==A+"r"||x.Name==A+"fld"))
                {
                    var body=run.Element(A+"t")?.Value;
                    if(string.IsNullOrWhiteSpace(body))continue;
                    var declarations=inherited.Select(e=>e?.Element(A+"defRPr")).Prepend(run.Element(A+"rPr"));
                    void Include(string slot)
                    {
                        var f=declarations.Select(e=>(string?)e?.Element(A+slot)?.Attribute("typeface")).FirstOrDefault(x=>!string.IsNullOrWhiteSpace(x));
                        if(f==null&&slot=="latin")f=style=="titleStyle"?"+mj-lt":"+mn-lt";
                        if(f!=null&&f.StartsWith('+'))
                        {
                            var family=themeFonts?.Element(A+(f.StartsWith("+mj")?"majorFont":"minorFont"));
                            var cyrillic=body.Any(ch=>ch>='\u0400'&&ch<='\u052f');
                            var alt=cyrillic?(string?)family?.Elements(A+"font").FirstOrDefault(x=>(string?)x.Attribute("script")=="Cyrl")?.Attribute("typeface"):null;
                            f=string.IsNullOrWhiteSpace(alt)?(string?)family?.Element(A+slot)?.Attribute("typeface"):alt;
                        }
                        if(!string.IsNullOrWhiteSpace(f)&&f.Length<=128&&!f.StartsWith('+'))fonts.Add(f.Trim().TrimStart('@'));
                    }
                    Include("latin");
                    if(body.Any(ch=>ch>='\u3000'&&ch<='\ud7af'))Include("ea");
                    if(body.Any(ch=>ch>='\u0590'&&ch<='\u08ff'))Include("cs");
                }
            }
            nodes.Remove(name);links.Remove(name);
        }
        foreach(var embedded in presentation.Descendants(P+"embeddedFont"))
            if(embedded.Element(P+"font")?.Attribute("typeface") is {} face&&embedded.Elements().Any(e=>e.Attribute(R+"id")!=null))fonts.Remove(face.Value);
        return new(text,empty.ToArray(),fonts.Order().ToArray(),Convert.ToHexString(visual.GetHashAndReset()));
    }
    static bool VisibleGraphic(XElement tree)
    {
        if(tree.Descendants().Any(e=>e.Name==P+"pic"||e.Name==P+"graphicFrame"||e.Name==P+"cxnSp"||e.Name==A+"blip"))return true;
        return tree.Descendants(P+"sp").Any(s=>!s.Descendants(P+"ph").Any()&&s.Element(P+"spPr") is {} props&&
            (props.Elements().Any(p=>p.Name.LocalName is "solidFill" or "gradFill" or "pattFill" or "custGeom")||
            props.Element(A+"ln") is {} ln&&ln.Element(A+"noFill")==null||
            s.Element(P+"style")!=null&&props.Element(A+"noFill")==null));
    }
}
