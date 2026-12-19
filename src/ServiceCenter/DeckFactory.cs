using System.IO;
using System.IO.Compression;
using System.Xml.Linq;
namespace ServiceCenter;
public static class DeckFactory
{
    public static void Empty(string path)=>Create(path,null);
    public static void FromPages(string path,PresenterDocument pages)=>Create(path,pages);
    public static void FromPicture(string path,string picture)
    {
        var bitmap=new System.Windows.Media.Imaging.BitmapImage();bitmap.BeginInit();bitmap.CacheOption=System.Windows.Media.Imaging.BitmapCacheOption.OnLoad;bitmap.DecodePixelWidth=1920;bitmap.UriSource=new Uri(Path.GetFullPath(picture));bitmap.EndInit();bitmap.Freeze();
        var pages=new PresenterDocument();var canvas=new System.Windows.Controls.Canvas{Width=1280,Height=720,Background=System.Windows.Media.Brushes.Black};double scale=Math.Min(1280d/bitmap.PixelWidth,720d/bitmap.PixelHeight);var image=new System.Windows.Controls.Image{Source=bitmap,Width=bitmap.PixelWidth*scale,Height=bitmap.PixelHeight*scale};System.Windows.Controls.Canvas.SetLeft(image,(1280-image.Width)/2);System.Windows.Controls.Canvas.SetTop(image,(720-image.Height)/2);canvas.Children.Add(image);pages.Slides.Add(canvas);FromPages(path,pages);
    }
    static void Create(string path,PresenterDocument? pages)
    {
        XNamespace p="http://schemas.openxmlformats.org/presentationml/2006/main",a="http://schemas.openxmlformats.org/drawingml/2006/main",r="http://schemas.openxmlformats.org/officeDocument/2006/relationships",pr="http://schemas.openxmlformats.org/package/2006/relationships",ct="http://schemas.openxmlformats.org/package/2006/content-types";
        var files=new Dictionary<string,byte[]>();
        using(var template=typeof(DeckFactory).Assembly.GetManifestResourceStream("ServiceCenter.Assets.blank.pptx")!)
        using(var source=new ZipArchive(template,ZipArchiveMode.Read))
        foreach(var entry in source.Entries.Where(e=>e.FullName.StartsWith("ppt/slideMasters/")||e.FullName.StartsWith("ppt/slideLayouts/")||e.FullName.StartsWith("ppt/theme/"))){using var input=entry.Open();using var bytes=new MemoryStream();input.CopyTo(bytes);files[entry.FullName]=bytes.ToArray();}
        void Xml(string name,XElement root)=>files[name]=System.Text.Encoding.UTF8.GetBytes(new XDocument(root).ToString(SaveOptions.DisableFormatting));
        XElement Rel(string id,string type,string target)=>new(pr+"Relationship",new XAttribute("Id",id),new XAttribute("Type",r.NamespaceName+"/"+type),new XAttribute("Target",target));
        XElement Point(string name,string x,string y,long first,long second)=>new(a+name,new XAttribute(x,first),new XAttribute(y,second));
        int count=pages?.Slides.Count??1;double width=pages?.Slides[0].Width??1280,height=pages?.Slides[0].Height??720;
        var types=new XElement(ct+"Types");
        foreach(var pair in new[]{("rels","application/vnd.openxmlformats-package.relationships+xml"),("xml","application/xml"),("png","image/png")})types.Add(new XElement(ct+"Default",new XAttribute("Extension",pair.Item1),new XAttribute("ContentType",pair.Item2)));
        types.Add(new XElement(ct+"Override",new XAttribute("PartName","/ppt/presentation.xml"),new XAttribute("ContentType","application/vnd.openxmlformats-officedocument.presentationml.presentation.main+xml")));
        foreach(string part in files.Keys.Where(k=>!k.Contains("/_rels/")&&k.EndsWith(".xml"))){string type=part.Contains("/theme/")?"application/vnd.openxmlformats-officedocument.theme+xml":part.Contains("/slideMasters/")?"application/vnd.openxmlformats-officedocument.presentationml.slideMaster+xml":"application/vnd.openxmlformats-officedocument.presentationml.slideLayout+xml";types.Add(new XElement(ct+"Override",new XAttribute("PartName","/"+part),new XAttribute("ContentType",type)));}
        Xml("_rels/.rels",new XElement(pr+"Relationships",Rel("rId1","officeDocument","ppt/presentation.xml")));
        var slideIds=new XElement(p+"sldIdLst");var relations=new XElement(pr+"Relationships");
        relations.Add(Rel("rIdMaster","slideMaster","slideMasters/slideMaster1.xml"));
        for(int i=0;i<count;i++)
        {
            string name="slide"+(i+1)+".xml",id="rId"+(i+1);
            slideIds.Add(new XElement(p+"sldId",new XAttribute("id",256+i),new XAttribute(r+"id",id)));relations.Add(Rel(id,"slide","slides/"+name));
            types.Add(new XElement(ct+"Override",new XAttribute("PartName","/ppt/slides/"+name),new XAttribute("ContentType","application/vnd.openxmlformats-officedocument.presentationml.slide+xml")));
            var nv=new XElement(p+"nvGrpSpPr",new XElement(p+"cNvPr",new XAttribute("id",1),new XAttribute("name","")),new XElement(p+"cNvGrpSpPr"),new XElement(p+"nvPr"));
            var transform=new XElement(a+"xfrm",Point("off","x","y",0,0),Point("ext","cx","cy",0,0),Point("chOff","x","y",0,0),Point("chExt","cx","cy",0,0));var tree=new XElement(p+"spTree",nv,new XElement(p+"grpSpPr",transform));
            var slideRelations=new XElement(pr+"Relationships",Rel("rIdLayout","slideLayout","../slideLayouts/slideLayout1.xml"));
            if(pages!=null)
            {
                string image="page"+i+".png";files["ppt/media/"+image]=SlideBitmap.Encode(pages.Slides[i]);
                var picNv=new XElement(p+"nvPicPr",new XElement(p+"cNvPr",new XAttribute("id",2),new XAttribute("name",image)),new XElement(p+"cNvPicPr"),new XElement(p+"nvPr"));
                var fill=new XElement(p+"blipFill",new XElement(a+"blip",new XAttribute(r+"embed","rIdImage")),new XElement(a+"stretch",new XElement(a+"fillRect")));
                double fit=Math.Min(width/pages.Slides[i].Width,height/pages.Slides[i].Height),pw=pages.Slides[i].Width*fit,ph=pages.Slides[i].Height*fit;
                var picTransform=new XElement(a+"xfrm",Point("off","x","y",(long)((width-pw)/2*9525),(long)((height-ph)/2*9525)),Point("ext","cx","cy",(long)(pw*9525),(long)(ph*9525)));
                tree.Add(new XElement(p+"pic",picNv,fill,new XElement(p+"spPr",picTransform,new XElement(a+"prstGeom",new XAttribute("prst","rect"),new XElement(a+"avLst")))));
                slideRelations.Add(Rel("rIdImage","image","../media/"+image));
            }
            var background=new XElement(p+"bg",new XElement(p+"bgPr",new XElement(a+"solidFill",new XElement(a+"srgbClr",new XAttribute("val",pages==null?"233339":"FFFFFF")))));
            Xml("ppt/slides/"+name,new XElement(p+"sld",new XAttribute(XNamespace.Xmlns+"a",a),new XAttribute(XNamespace.Xmlns+"r",r),new XElement(p+"cSld",background,tree),new XElement(p+"clrMapOvr",new XElement(a+"masterClrMapping"))));
            Xml("ppt/slides/_rels/"+name+".rels",slideRelations);
        }
        var presentation=new XElement(p+"presentation",new XAttribute(XNamespace.Xmlns+"a",a),new XAttribute(XNamespace.Xmlns+"r",r),new XElement(p+"sldMasterIdLst",new XElement(p+"sldMasterId",new XAttribute("id",2147483648),new XAttribute(r+"id","rIdMaster"))),slideIds);
        presentation.Add(new XElement(p+"sldSz",new XAttribute("cx",(long)(width*9525)),new XAttribute("cy",(long)(height*9525))));presentation.Add(new XElement(p+"notesSz",new XAttribute("cx",6858000),new XAttribute("cy",9144000)));
        Xml("ppt/presentation.xml",presentation);Xml("ppt/_rels/presentation.xml.rels",relations);Xml("[Content_Types].xml",types);
        using var file=File.Create(path);using var zip=new ZipArchive(file,ZipArchiveMode.Create);foreach(var entry in files){using var stream=zip.CreateEntry(entry.Key).Open();stream.Write(entry.Value);}
    }
}
