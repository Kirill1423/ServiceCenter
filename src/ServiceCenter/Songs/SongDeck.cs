// SPDX-License-Identifier: GPL-3.0-only
using System.IO;
using System.IO.Packaging;
using System.Xml;
using System.Xml.Linq;

namespace ServiceCenter;

// Construct a new presentation. No slides, notes, author data or macros are copied from the sample.
internal sealed class SongDeck : IDisposable
{
    static readonly XNamespace P="http://schemas.openxmlformats.org/presentationml/2006/main";
    static readonly XNamespace A="http://schemas.openxmlformats.org/drawingml/2006/main";
    static readonly XNamespace R="http://schemas.openxmlformats.org/officeDocument/2006/relationships";
    const string Type="application/vnd.openxmlformats-officedocument.presentationml.";
    const int Emu=12700;
    readonly Stream stream;
    readonly Package source;
    readonly PackagePart slide,layout,master;
    readonly XElement page,size,body,run;
    readonly XElement? paragraph;
    readonly SongLayout metrics;
    static InvalidDataException Unsupported()=>new("Выберите слайд PPTX с обычным текстовым блоком / Виберіть слайд PPTX зі звичайним текстовим блоком");
    static XElement Read(PackagePart part)
    {
        using var input=part.GetStream(FileMode.Open,FileAccess.Read);
        using var reader=XmlReader.Create(input,new XmlReaderSettings{DtdProcessing=DtdProcessing.Prohibit,XmlResolver=null,MaxCharactersInDocument=8_000_000});
        return XElement.Load(reader,LoadOptions.PreserveWhitespace);
    }
    static void Write(PackagePart part,XElement xml)
    {
        using var stream=part.GetStream(FileMode.Create,FileAccess.Write);
        xml.Save(stream,SaveOptions.DisableFormatting);
    }
    static PackagePart Child(PackagePart part,PackageRelationship rel)
    {
        if(rel.TargetMode!=TargetMode.Internal)throw Unsupported();
        return part.Package.GetPart(PackUriHelper.ResolvePartUri(part.Uri,rel.TargetUri));
    }
    static PackagePart Child(PackagePart part,string type)=>Child(part,part.GetRelationshipsByType(R.NamespaceName+"/"+type).Single());
    static void Link(PackagePart from,PackagePart to,string type,string id)=>
        from.CreateRelationship(PackUriHelper.GetRelativeUri(from.Uri,to.Uri),TargetMode.Internal,R.NamespaceName+"/"+type,id);
    public SongDeck(SongTemplate style)
    {
        stream=style.Sample==null?typeof(SongDeck).Assembly.GetManifestResourceStream("ServiceCenter.Assets.blank.pptx")!:File.OpenRead(style.Sample);
        try
        {
            source=Package.Open(stream,FileMode.Open,FileAccess.Read);
            var main=source.GetPart(new Uri("/ppt/presentation.xml",UriKind.Relative));
            var tree=Read(main);
            var id=tree.Element(P+"sldIdLst")?.Elements(P+"sldId").ElementAtOrDefault(style.Page-1);
            if(id?.Attribute(R+"id") is not {} rid)throw Unsupported();
            slide=Child(main,main.GetRelationship(rid.Value));
            layout=Child(slide,"slideLayout");master=Child(layout,"slideMaster");
            if(style.Sample==null)
            {
                size=new XElement(P+"sldSz",new XAttribute("cx",12192000),new XAttribute("cy",6858000));
                page=BuiltIn(style);
            }
            else
            {
                size=tree.Element(P+"sldSz")??throw Unsupported();
                page=Read(slide);
            }
            Clean(page);
            page.SetAttributeValue("show",null);
            var content=page.Element(P+"cSld")??throw Unsupported();
            var shapes=content.Descendants(P+"sp").Where(s=>s.Element(P+"txBody")!=null).ToList();
            var shape=shapes.OrderByDescending(s=>s.Descendants(A+"t").Any(t=>t.Value.Contains("{{text}}",StringComparison.OrdinalIgnoreCase)))
                .ThenByDescending(s=>s.Descendants(A+"t").Sum(t=>t.Value.Length)).FirstOrDefault()??throw Unsupported();
            foreach(var other in content.Descendants(P+"sp").Where(s=>s!=shape).ToArray())
            {
                // An empty placeholder would inherit sample text from the layout in Impress.
                if(other.Descendants(P+"ph").Any())other.Remove();
                else other.Element(P+"txBody")?.Remove();
            }
            if(content.Descendants(P+"graphicFrame").Any()||content.Descendants(P+"oleObj").Any())throw Unsupported();
            body=shape.Element(P+"txBody")!;
            var first=body.Elements(A+"p").FirstOrDefault(line=>line.Descendants(A+"t").Any(t=>!string.IsNullOrWhiteSpace(t.Value)))??body.Element(A+"p");
            paragraph=first?.Element(A+"pPr");
            run=first?.Elements(A+"r").FirstOrDefault(x=>!string.IsNullOrWhiteSpace(x.Element(A+"t")?.Value))?.Element(A+"rPr")
                ??first?.Element(A+"endParaRPr")??new XElement(A+"rPr");
            run=new XElement(run){Name=A+"rPr"};
            var props=body.Element(A+"bodyPr")??throw Unsupported();
            props.Elements().Where(e=>e.Name==A+"normAutofit"||e.Name==A+"spAutoFit"||e.Name==A+"noAutofit").Remove();
            props.SetAttributeValue("wrap","none");
            var box=shape.Element(P+"spPr")?.Element(A+"xfrm")?.Element(A+"ext");
            double width=(double?)box?.Attribute("cx")??(double?)size.Attribute("cx")??0;
            double height=(double?)box?.Attribute("cy")??(double?)size.Attribute("cy")??0;
            width-=((double?)props.Attribute("lIns")??91440)+((double?)props.Attribute("rIns")??91440);
            height-=((double?)props.Attribute("tIns")??45720)+((double?)props.Attribute("bIns")??45720);
            if(width<Emu||height<Emu||!double.IsFinite(width+height))throw Unsupported();
            if(style.Sample!=null&&style.OverrideSampleFont)
            {
                var latin=run.Element(A+"latin");
                if(latin==null)
                {
                    latin=new XElement(A+"latin");
                    // DrawingML orders font children before symbols, links and extensions.
                    var after=run.Elements().FirstOrDefault(e=>e.Name.LocalName is "ea" or "cs" or "sym" or "hlinkClick" or "hlinkMouseOver" or "rtl" or "extLst");
                    if(after==null)run.Add(latin);else after.AddBeforeSelf(latin);
                }
                latin.SetAttributeValue("typeface",style.Font);
            }
            string font=(string?)run.Element(A+"latin")?.Attribute("typeface")??style.Font;
            if(!ProjectionProfile.ValidFont(font)||font.StartsWith('+'))font="Arial";
            int points=Math.Clamp(((int?)run.Attribute("sz")??style.Points*100)/100,1,240);
            bool bold=(string?)run.Attribute("b") is not ("0" or "false");
            metrics=new SongLayout(style.Key,style.Lines,width/Emu,height/Emu,font,bold,points);
            body.Elements(A+"p").Remove();
        }
        catch{source?.Close();stream.Dispose();throw;}
    }
    public void Dispose(){source.Close();stream.Dispose();}
    static void Clean(XElement xml)
    {
        xml.Descendants().Where(e=>e.Name==P+"transition"||e.Name==P+"timing"||e.Name==P+"controls"||
            e.Name==P+"custDataLst"||e.Name==A+"hlinkClick"||e.Name==A+"hlinkMouseOver"||
            e.Name.LocalName is "audioFile" or "videoFile" or "quickTimeFile" or "media" or "creationId").ToArray().Remove();
        xml.Descendants().Where(e=>e.Name.LocalName=="ext"&&e.Attribute("uri")!=null&&!e.HasElements).ToArray().Remove();
    }
    static XElement BuiltIn(SongTemplate t)
    {
        long band=t.Key?6858000L*t.Band/100:6858000;
        var fill=t.Key?$"""<a:solidFill><a:srgbClr val="000000"><a:alpha val="{t.Opacity*1000}"/></a:srgbClr></a:solidFill>""":"<a:noFill/>";
        var outline=t.Key?"""<a:ln w="33020"><a:solidFill><a:srgbClr val="000000"/></a:solidFill><a:round/></a:ln>""":"";
        var shadow=t.Key?"""<a:effectLst><a:outerShdw blurRad="33020" dist="19050" dir="2700000" rotWithShape="0"><a:srgbClr val="000000"><a:alpha val="70000"/></a:srgbClr></a:outerShdw></a:effectLst>""":"";
        var root=XElement.Parse($"""
            <p:sld xmlns:p="{P}" xmlns:a="{A}" xmlns:r="{R}" showMasterSp="0">
              <p:cSld><p:bg><p:bgPr><a:solidFill><a:srgbClr val="{t.Background[1..]}"/></a:solidFill></p:bgPr></p:bg>
              <p:spTree><p:nvGrpSpPr><p:cNvPr id="1" name=""/><p:cNvGrpSpPr/><p:nvPr/></p:nvGrpSpPr>
              <p:grpSpPr/><p:sp><p:nvSpPr><p:cNvPr id="2" name="Lyrics"/><p:cNvSpPr txBox="1"/><p:nvPr/></p:nvSpPr>
              <p:spPr><a:xfrm><a:off x="0" y="{6858000-band}"/><a:ext cx="12192000" cy="{band}"/></a:xfrm>
              <a:prstGeom prst="rect"><a:avLst/></a:prstGeom>{fill}<a:ln><a:noFill/></a:ln></p:spPr>
              <p:txBody><a:bodyPr anchor="ctr" lIns="304800" rIns="304800" tIns="50800" bIns="50800"/><a:lstStyle/>
              <a:p><a:pPr algn="ctr"><a:buNone/></a:pPr><a:r><a:rPr sz="{t.Points*100}" b="1">{outline}
              <a:solidFill><a:srgbClr val="{t.Foreground[1..]}"/></a:solidFill>{shadow}<a:latin/></a:rPr><a:t>Lyrics</a:t></a:r></a:p>
              </p:txBody></p:sp></p:spTree></p:cSld><p:clrMapOvr><a:masterClrMapping/></p:clrMapOvr></p:sld>
            """);
        root.Descendants(A+"latin").Single().SetAttributeValue("typeface",t.Font);
        return root;
    }
    static void Resources(Package target,PackagePart from,PackagePart to,XElement xml)
    {
        var referenced=xml.DescendantsAndSelf().Attributes().Where(a=>a.Name.Namespace==R).Select(a=>a.Value).ToHashSet();
        foreach(var rel in from.GetRelationships())
        {
            if(!referenced.Contains(rel.Id)||!rel.RelationshipType.EndsWith("/image",StringComparison.Ordinal))continue;
            var part=Child(from,rel);
            if(!part.ContentType.StartsWith("image/",StringComparison.OrdinalIgnoreCase))throw Unsupported();
            if(!target.PartExists(part.Uri))
            {
                var copy=target.CreatePart(part.Uri,part.ContentType,CompressionOption.Normal);
                using var input=part.GetStream(FileMode.Open,FileAccess.Read);
                using var output=copy.GetStream(FileMode.Create,FileAccess.Write);
                var buffer=new byte[65536];int count,total=0;
                while((count=input.Read(buffer))!=0)
                {
                    if((total+=count)>64*1024*1024)throw Unsupported();
                    output.Write(buffer,0,count);
                }
            }
            Link(to,target.GetPart(part.Uri),"image",rel.Id);
        }
        var valid=to.GetRelationships().Select(r=>r.Id).ToHashSet();
        if(referenced.Except(valid).Any())throw Unsupported();
    }
    PackagePart CopyDesign(Package target,PackagePart main)
    {
        var theme=Child(master,"theme");
        var m=target.CreatePart(master.Uri,master.ContentType,CompressionOption.Normal);
        var l=target.CreatePart(layout.Uri,layout.ContentType,CompressionOption.Normal);
        var t=target.CreatePart(theme.Uri,theme.ContentType,CompressionOption.Normal);
        Link(main,m,"slideMaster","rMaster");Link(m,t,"theme","rTheme");Link(l,m,"slideMaster","rMaster");
        Link(m,l,"slideLayout","rLayout");
        var masterXml=Read(master);
        var list=masterXml.Element(P+"sldLayoutIdLst")??throw Unsupported();
        list.ReplaceNodes(new XElement(P+"sldLayoutId",new XAttribute("id",2147483649u),new XAttribute(R+"id","rLayout")));
        foreach(var (original,copy,xml) in new[]{(theme,t,Read(theme)),(layout,l,Read(layout)),(master,m,masterXml)})
        {
            foreach(var placeholder in xml.Descendants(P+"sp").Where(s=>s.Descendants(P+"ph").Any()))
                foreach(var sample in placeholder.Descendants(A+"t"))sample.Value="";
            Clean(xml);Resources(target,original,copy,xml);Write(copy,xml);
        }
        return l;
    }
    void Fill(SongPage item)
    {
        var name=item.Label==""?(item.Source+1).ToString():item.Label;
        page.Element(P+"cSld")!.SetAttributeValue("name",item.Total>1?$"{name} · {item.Number}/{item.Total}":name);
        body.Elements(A+"p").Remove();
        var rPr=new XElement(run);
        rPr.SetAttributeValue("sz",metrics.Hundredths(item.Lines));
        var para=new XElement(A+"p",paragraph==null?new XElement(A+"pPr"):new XElement(paragraph));
        foreach(var line in item.Lines)
        {
            if(para.Element(A+"r")!=null)para.Add(new XElement(A+"br",new XElement(rPr)));
            para.Add(new XElement(A+"r",new XElement(rPr),new XElement(A+"t",line)));
        }
        body.Add(para);
    }
    public List<SongPage> Save(string path,SongText song,CancellationToken token)
    {
        var pages=song.Pages(metrics,token);
        if(pages.Count==0)throw Unsupported();
        using(var package=Package.Open(path,FileMode.CreateNew,FileAccess.ReadWrite))
        {
            var main=package.CreatePart(new Uri("/ppt/presentation.xml",UriKind.Relative),Type+"presentation.main+xml",CompressionOption.Normal);
            package.CreateRelationship(main.Uri,TargetMode.Internal,R.NamespaceName+"/officeDocument","rPresentation");
            var outputLayout=CopyDesign(package,main);
            var ids=new XElement(P+"sldIdLst");
            for(int i=0;i<pages.Count;i++)
            {
                token.ThrowIfCancellationRequested();
                string id="rSlide"+(i+1);
                var part=package.CreatePart(new Uri($"/ppt/slides/slide{i+1}.xml",UriKind.Relative),Type+"slide+xml",CompressionOption.Normal);
                Link(part,outputLayout,"slideLayout","rLayout");Link(main,part,"slide",id);
                ids.Add(new XElement(P+"sldId",new XAttribute("id",256+i),new XAttribute(R+"id",id)));
                Fill(pages[i]);
                Resources(package,slide,part,page);Write(part,page);
            }
            Write(main,new XElement(P+"presentation",new XAttribute(XNamespace.Xmlns+"p",P),new XAttribute(XNamespace.Xmlns+"r",R),
                new XElement(P+"sldMasterIdLst",new XElement(P+"sldMasterId",new XAttribute("id",2147483648u),new XAttribute(R+"id","rMaster"))),
                ids,new XElement(size),new XElement(P+"notesSz",new XAttribute("cx",6858000),new XAttribute("cy",9144000))));
            PowerPointNotes.WriteNew(package,pages.Select(p=>p.Note).ToArray(),token);
        }
        var words=Telegram.PresentationComparison.ReadSlides(path,token);
        var notes=PowerPointNotes.ReadAll(path,token);
        if(!words.SequenceEqual(pages.Select(p=>string.Join("\n",p.Lines)))||!notes.SequenceEqual(pages.Select(p=>p.Note)))
            throw new InvalidDataException("Проверка текста и заметок не пройдена / Перевірку тексту й нотаток не пройдено");
        return pages;
    }
}
