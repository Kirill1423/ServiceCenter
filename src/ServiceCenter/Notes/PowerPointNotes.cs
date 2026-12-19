// SPDX-License-Identifier: GPL-3.0-only
using System.IO;
using System.IO.Packaging;
using System.Xml;
using System.Xml.Linq;

namespace ServiceCenter;

// Slide order is defined by sldIdLst. Notes part numbers are independent of slide numbers.
internal sealed class PowerPointNotes
{
    readonly Package package;
    readonly PackagePart main;
    readonly XElement presentation;
    readonly XNamespace p,a,r;
    readonly PackagePart[] slides;
    const string ContentType="application/vnd.openxmlformats-officedocument.presentationml.";

    static XDocument Read(PackagePart part)
    {
        using var stream=part.GetStream(FileMode.Open,FileAccess.Read);
        using var reader=XmlReader.Create(stream,new XmlReaderSettings{
            DtdProcessing=DtdProcessing.Prohibit,XmlResolver=null,MaxCharactersInDocument=8_000_000});
        return XDocument.Load(reader,LoadOptions.PreserveWhitespace);
    }
    static void Write(PackagePart part,XElement root)
    {
        using var stream=part.GetStream(FileMode.Create,FileAccess.Write);
        root.Save(stream,SaveOptions.DisableFormatting);
    }
    PackagePart Resolve(PackageRelationship rel)
    {
        if(rel.TargetMode!=TargetMode.Internal)throw new InvalidDataException("External presentation part");
        return package.GetPart(PackUriHelper.ResolvePartUri(rel.SourceUri,rel.TargetUri));
    }
    PackagePart? Related(PackagePart source,string type)
    {
        var rel=source.GetRelationshipsByType(r.NamespaceName+"/"+type).SingleOrDefault();
        return rel==null?null:Resolve(rel);
    }
    PackageRelationship Link(PackagePart from,PackagePart to,string type)=>
        from.CreateRelationship(PackUriHelper.GetRelativeUri(from.Uri,to.Uri),TargetMode.Internal,r.NamespaceName+"/"+type);

    PowerPointNotes(Package file)
    {
        package=file;
        main=Resolve(file.GetRelationships().Single(rel=>rel.RelationshipType.EndsWith("/officeDocument",StringComparison.Ordinal)));
        presentation=Read(main).Root!;
        p=presentation.Name.Namespace;
        bool strict=p.NamespaceName=="http://purl.oclc.org/ooxml/presentationml/main";
        a=strict?"http://purl.oclc.org/ooxml/drawingml/main":"http://schemas.openxmlformats.org/drawingml/2006/main";
        r=strict?"http://purl.oclc.org/ooxml/officeDocument/relationships":"http://schemas.openxmlformats.org/officeDocument/2006/relationships";
        var ids=presentation.Element(p+"sldIdLst")?.Elements(p+"sldId").Take(501).ToArray();
        if(ids==null || ids.Length is 0 or >500)throw new InvalidDataException("Slide count");
        slides=ids.Select(id=>Resolve(main.GetRelationship((string)id.Attribute(r+"id")!))).ToArray();
    }

    XElement Tree(XElement root)=>root.Element(p+"cSld")?.Element(p+"spTree")??throw new InvalidDataException("Missing shape tree");
    XElement? Body(XElement root)=>Tree(root).Elements(p+"sp").SingleOrDefault(shape=>
        (string?)shape.Element(p+"nvSpPr")?.Element(p+"nvPr")?.Element(p+"ph")?.Attribute("type")=="body");

    string Text(XElement root)
    {
        var body=Body(root)?.Element(p+"txBody");
        if(body==null)return "";
        var lines=body.Elements(a+"p").Select(line=>string.Concat(line.Elements().Select(item=>
            item.Name==a+"br"?"\n":item.Element(a+"t")?.Value??"")));
        return string.Join("\n",lines).ReplaceLineEndings("\n");
    }

    public static string[] ReadAll(string path,CancellationToken token)
    {
        using var package=Package.Open(path,FileMode.Open,FileAccess.Read,FileShare.Read);
        var file=new PowerPointNotes(package);
        var seen=new HashSet<Uri>();
        var result=new List<string>();
        long total=0;
        foreach(var slide in file.slides)
        {
            token.ThrowIfCancellationRequested();
            var part=file.Related(slide,"notesSlide");
            if(part==null){result.Add("");continue;}
            if(!seen.Add(part.Uri)||file.Related(part,"slide")?.Uri!=slide.Uri)
                throw new InvalidDataException("Ambiguous slide notes");
            var root=Read(part).Root!;
            if(root.Name!=file.p+"notes")throw new InvalidDataException("Invalid notes part");
            var value=file.Text(root);
            total+=value.Length;
            if(total>4_000_000)throw new InvalidDataException("Notes too long");
            result.Add(value);
        }
        return result.ToArray();
    }

    PackagePart NewPart(string folder,string kind)
    {
        int number=1;
        Uri uri;
        do{uri=new Uri($"/ppt/{folder}/{kind}{number++}.xml",UriKind.Relative);}while(package.PartExists(uri));
        return package.CreatePart(uri,ContentType+kind+"+xml",CompressionOption.Normal);
    }
    XElement Placeholder(uint id,bool body,bool master)
    {
        var ph=new XElement(p+"ph",new XAttribute("type",body?"body":"sldImg"));
        if(body)ph.Add(new XAttribute("idx",1));
        var properties=new XElement(p+"spPr");
        if(master)
        {
            long w=(long?)presentation.Element(p+"notesSz")?.Attribute("cx")??6858000;
            long h=(long?)presentation.Element(p+"notesSz")?.Attribute("cy")??9144000;
            properties.Add(new XElement(a+"xfrm",
                new XElement(a+"off",new XAttribute("x",w/12),new XAttribute("y",body?h/2:h/12)),
                new XElement(a+"ext",new XAttribute("cx",w*5/6),new XAttribute("cy",h*5/12))));
        }
        var shape=new XElement(p+"sp",
            new XElement(p+"nvSpPr",
                new XElement(p+"cNvPr",new XAttribute("id",id),new XAttribute("name",body?"Notes":"Slide image")),
                new XElement(p+"cNvSpPr"),new XElement(p+"nvPr",ph)),properties);
        if(body)shape.Add(new XElement(p+"txBody",new XElement(a+"bodyPr"),new XElement(a+"lstStyle"),new XElement(a+"p")));
        return shape;
    }
    XElement Page(bool master)
    {
        var tree=new XElement(p+"spTree",
            new XElement(p+"nvGrpSpPr",new XElement(p+"cNvPr",new XAttribute("id",1),new XAttribute("name","")),
                new XElement(p+"cNvGrpSpPr"),new XElement(p+"nvPr")),new XElement(p+"grpSpPr"),
            Placeholder(2,false,master),Placeholder(3,true,master));
        return new XElement(p+(master?"notesMaster":"notes"),new XAttribute(XNamespace.Xmlns+"p",p),
            new XAttribute(XNamespace.Xmlns+"a",a),new XAttribute(XNamespace.Xmlns+"r",r),
            new XElement(p+"cSld",tree));
    }

    PackagePart EnsureMaster()
    {
        if(Related(main,"notesMaster") is {} existing)return existing;
        var master=NewPart("notesMasters","notesMaster");
        var root=Page(true);
        var colors=new XElement(p+"clrMap",new XAttribute("bg1","lt1"),new XAttribute("tx1","dk1"),
            new XAttribute("bg2","lt2"),new XAttribute("tx2","dk2"));
        foreach(var key in new[]{"accent1","accent2","accent3","accent4","accent5","accent6","hlink","folHlink"})
            colors.Add(new XAttribute(key,key));
        root.Add(colors);
        var theme=Related(main,"theme");
        if(theme==null && main.GetRelationshipsByType(r.NamespaceName+"/slideMaster").FirstOrDefault() is {} rel)
            theme=Related(Resolve(rel),"theme");
        if(theme!=null)Link(master,theme,"theme");
        Write(master,root);
        var masterId=Link(main,master,"notesMaster").Id;
        var list=presentation.Element(p+"notesMasterIdLst");
        if(list==null)
        {
            list=new XElement(p+"notesMasterIdLst");
            if(presentation.Element(p+"sldMasterIdLst") is {} masters)masters.AddAfterSelf(list);
            else presentation.AddFirst(list);
        }
        list.ReplaceNodes(new XElement(p+"notesMasterId",new XAttribute(r+"id",masterId)));
        Write(main,presentation);
        return master;
    }

    void Set(int index,string text)
    {
        var slide=slides[index];
        var part=Related(slide,"notesSlide");
        XElement root;
        if(part==null)
        {
            part=NewPart("notesSlides","notesSlide");
            Link(slide,part,"notesSlide");
            Link(part,slide,"slide");
            Link(part,EnsureMaster(),"notesMaster");
            root=Page(false);
            root.Add(new XElement(p+"clrMapOvr",new XElement(a+"masterClrMapping")));
        }
        else root=Read(part).Root!;
        var shape=Body(root);
        if(shape==null)
        {
            var tree=Tree(root);
            uint id=checked(tree.Descendants(p+"cNvPr").Select(x=>(uint?)x.Attribute("id")??0).DefaultIfEmpty(0u).Max()+1);
            shape=Placeholder(id,true,false);
            if(tree.Element(p+"extLst") is {} ext)ext.AddBeforeSelf(shape);else tree.Add(shape);
        }
        var body=shape.Element(p+"txBody");
        if(body==null)
        {
            body=new XElement(p+"txBody",new XElement(a+"bodyPr"),new XElement(a+"lstStyle"));
            if(shape.Element(p+"extLst") is {} ext)ext.AddBeforeSelf(body);else shape.Add(body);
        }
        body.Elements(a+"p").Remove();
        foreach(string line in text.Split('\n'))
        {
            var paragraph=new XElement(a+"p");
            if(line.Length>0)paragraph.Add(new XElement(a+"r",new XElement(a+"t",line)));
            body.Add(paragraph);
        }
        Write(part,root);
    }

    internal static void WriteNew(Package package,IReadOnlyList<string> notes,CancellationToken token)
    {
        var file=new PowerPointNotes(package);
        if(file.slides.Length!=notes.Count)throw new InvalidDataException("Slide count");
        for(int i=0;i<notes.Count;i++)
        {
            token.ThrowIfCancellationRequested();
            if(notes[i].Length!=0)file.Set(i,notes[i]);
        }
    }
    public static void EditCopy(string path,int index,string text)
    {
        using var file=Package.Open(path,FileMode.Open,FileAccess.ReadWrite);
        if(file.GetParts().Any(part=>part.Uri.OriginalString.StartsWith("/_xmlsignatures/",StringComparison.OrdinalIgnoreCase)))
            throw new InvalidDataException("Подписанная презентация / Підписана презентація");
        new PowerPointNotes(file).Set(index,text);
    }
}
