using System.IO;
using System.IO.Compression;
using System.Xml;
using System.Xml.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace ServiceCenter;
public sealed class PresenterDocument
{
    static readonly XNamespace P="http://schemas.openxmlformats.org/presentationml/2006/main",A="http://schemas.openxmlformats.org/drawingml/2006/main",R="http://schemas.openxmlformats.org/officeDocument/2006/relationships";
    public List<Canvas> Slides {get;}=new();
    internal Canvas[]? OriginalSlides {get;set;}
    internal string[]? SongLines {get;set;}
    public List<XDocument> SlideXml {get;}=new();
    public List<string> SlideParts {get;}=new();
    public string SourcePath {get;internal set;}="";
    internal SlideArchive? Archive {get;set;}
    internal string? CacheKey {get;set;}
    public SpeakerNotes? Notes {get;internal set;}
    public bool OfficeRendered {get;internal set;}
    public string? RenderWarning {get;internal set;}
    public bool HasUnsupported {get;private set;}
    public static PresenterDocument Load(string path)
    {
        if(!path.EndsWith(".pptx",StringComparison.OrdinalIgnoreCase))throw new NotSupportedException("Пока доступны слайды PPTX. / Поки доступні слайди PPTX.");
        using var zip=ZipFile.OpenRead(path);var doc=new PresenterDocument{SourcePath=path};
        XDocument Xml(string part){var entry=zip.GetEntry(part)??throw new InvalidDataException("Missing part: "+part);using var stream=entry.Open();using var reader=XmlReader.Create(stream,new XmlReaderSettings{DtdProcessing=DtdProcessing.Prohibit,XmlResolver=null,MaxCharactersInDocument=16_000_000});return XDocument.Load(reader,LoadOptions.PreserveWhitespace);}
        string Resolve(string source,string target)=>new Uri(new Uri("http://package/"+source),target).AbsolutePath.TrimStart('/');
        Dictionary<string,string> Rels(string part){var folder=part[..(part.LastIndexOf('/')+1)];var name=part[(part.LastIndexOf('/')+1)..];string relPart=folder+"_rels/"+name+".rels";if(zip.GetEntry(relPart)==null)return new();return Xml(relPart).Root!.Elements().Where(e=>(string?)e.Attribute("TargetMode")!="External").ToDictionary(e=>(string)e.Attribute("Id")!,e=>Resolve(part,(string)e.Attribute("Target")!));}
        string? Related(string part,string type){var folder=part[..(part.LastIndexOf('/')+1)];string relPart=folder+"_rels/"+part[(part.LastIndexOf('/')+1)..]+".rels";if(zip.GetEntry(relPart)==null)return null;var rel=Xml(relPart).Root!.Elements().FirstOrDefault(e=>((string?)e.Attribute("Type"))?.EndsWith('/'+type)==true&&(string?)e.Attribute("TargetMode")!="External");return rel==null?null:Resolve(part,(string)rel.Attribute("Target")!);}
        var presentation=Xml("ppt/presentation.xml");var size=presentation.Root!.Element(P+"sldSz");double width=Num(size,"cx",12192000)/9525,height=Num(size,"cy",6858000)/9525;
        if(width<=0||height<=0||width>10000||height>10000)throw new InvalidDataException("Invalid slide size");var links=Rels("ppt/presentation.xml");
        foreach(var id in presentation.Descendants(P+"sldId"))
        {
            string part=links[(string)id.Attribute(R+"id")!];var slide=Xml(part);string? lp=Related(part,"slideLayout"),mp=lp==null?null:Related(lp,"slideMaster"),tp=mp==null?null:Related(mp,"theme");var layout=lp==null?null:Xml(lp);var master=mp==null?null:Xml(mp);var theme=tp==null?null:Xml(tp);
            Brush Color(XElement? node,Brush fallback){if(node==null)return fallback;var rgb=node.DescendantsAndSelf(A+"srgbClr").FirstOrDefault();string? hex=(string?)rgb?.Attribute("val");var sys=node.DescendantsAndSelf(A+"sysClr").FirstOrDefault();hex??=(string?)sys?.Attribute("lastClr");var scheme=node.DescendantsAndSelf(A+"schemeClr").FirstOrDefault();if(hex==null&&scheme!=null){string name=(string?)scheme.Attribute("val")??"";name=(string?)master?.Root?.Element(P+"clrMap")?.Attribute(name)??name;var entry=theme?.Descendants(A+"clrScheme").FirstOrDefault()?.Element(A+name);var colorNode=entry?.Elements().FirstOrDefault();hex=(string?)colorNode?.Attribute(colorNode?.Name==A+"sysClr"?"lastClr":"val");}try{return hex==null?fallback:(Brush)new BrushConverter().ConvertFromString("#"+hex)!;}catch{return fallback;}}
            var bg=slide.Descendants(P+"bg").FirstOrDefault()??layout?.Descendants(P+"bg").FirstOrDefault()??master?.Descendants(P+"bg").FirstOrDefault();
            var canvas=new Canvas{Width=width,Height=height,Background=Color(bg,Brushes.White),ClipToBounds=true};var tree=slide.Descendants(P+"spTree").FirstOrDefault()??throw new InvalidDataException("Slide has no shapes");
            foreach(var shape in tree.Elements())
            {
                if(shape.Name==P+"nvGrpSpPr"||shape.Name==P+"grpSpPr")continue;
                var transform=shape.Element(P+"spPr")?.Element(A+"xfrm")??shape.Element(P+"xfrm");var placeholder=shape.Descendants(P+"ph").FirstOrDefault();string? kind=(string?)placeholder?.Attribute("type");
                var inherited=layout?.Descendants(P+"sp").FirstOrDefault(s=>{var ph=s.Descendants(P+"ph").FirstOrDefault();return ph!=null&&((string?)ph.Attribute("idx")??"0")==((string?)placeholder?.Attribute("idx")??"0")&&((string?)ph.Attribute("type")??"obj")== (kind??"obj");});
                transform??=inherited?.Element(P+"spPr")?.Element(A+"xfrm");double x=Num(transform?.Element(A+"off"),"x",0)/9525,y=Num(transform?.Element(A+"off"),"y",0)/9525,w=Num(transform?.Element(A+"ext"),"cx",width*9525)/9525,h=Num(transform?.Element(A+"ext"),"cy",height*9525)/9525;
                if(w<=0||h<=0)continue;if(transform?.Attribute("rot")!=null)doc.HasUnsupported=true;
                FrameworkElement? element=null;
                if(shape.Name==P+"sp"&&shape.Element(P+"txBody") is XElement body)
                {
                    var text=new TextBlock{TextWrapping=TextWrapping.Wrap,Foreground=Brushes.Black,FontSize=32,FontFamily=new FontFamily("Arial")};
                    var style=master?.Descendants(P+"txStyles").FirstOrDefault()?.Element(P+(kind is "title" or "ctrTitle"?"titleStyle":"bodyStyle"))?.Element(A+"lvl1pPr");
                    var layoutStyle=inherited?.Element(P+"txBody")?.Element(A+"lstStyle")?.Element(A+"lvl1pPr");var localStyle=body.Element(A+"lstStyle")?.Element(A+"lvl1pPr");
                    var paragraphs=body.Elements(A+"p").ToList();
                    for(int pi=0;pi<paragraphs.Count;pi++){
                        var p=paragraphs[pi];var pp=p.Element(A+"pPr")??inherited?.Descendants(A+"pPr").FirstOrDefault();string align=(string?)pp?.Attribute("algn")??(string?)localStyle?.Attribute("algn")??(string?)layoutStyle?.Attribute("algn")??(string?)style?.Attribute("algn")??(kind is "title" or "ctrTitle"?"ctr":"l");text.TextAlignment=align=="ctr"?TextAlignment.Center:align=="r"?TextAlignment.Right:TextAlignment.Left;
                        var defaults=pp?.Element(A+"defRPr")??localStyle?.Element(A+"defRPr")??layoutStyle?.Element(A+"defRPr")??style?.Element(A+"defRPr");
                        foreach(var run in p.Elements()){if(run.Name==A+"br"){text.Inlines.Add(new LineBreak());continue;}if(run.Name!=A+"r"&&run.Name!=A+"fld")continue;var rp=run.Element(A+"rPr");var inline=new Run((string?)run.Element(A+"t")??""){FontSize=Num(rp,"sz",Num(defaults,"sz",2400))/100*96/72,Foreground=Color(rp?.Element(A+"solidFill")??defaults?.Element(A+"solidFill"),Color(style,Color(new XElement(A+"schemeClr",new XAttribute("val","tx1")),Brushes.Black))),FontWeight=(string?)rp?.Attribute("b")=="1"?FontWeights.Bold:FontWeights.Normal,FontStyle=(string?)rp?.Attribute("i")=="1"?FontStyles.Italic:FontStyles.Normal};string? font=(string?)(rp?.Element(A+"latin")??defaults?.Element(A+"latin"))?.Attribute("typeface");if(font!=null&&!font.StartsWith('+'))inline.FontFamily=new FontFamily(font);text.Inlines.Add(inline);}
                        if(pi<paragraphs.Count-1)text.Inlines.Add(new LineBreak());
                    }
                    var properties=body.Element(A+"bodyPr");text.VerticalAlignment=((string?)properties?.Attribute("anchor")) switch{"ctr"=>VerticalAlignment.Center,"b"=>VerticalAlignment.Bottom,_=>VerticalAlignment.Top};
                    var host=new Grid{Background=Color(shape.Element(P+"spPr")?.Element(A+"solidFill"),Brushes.Transparent)};text.Margin=new Thickness(Num(properties,"lIns",91440)/9525,Num(properties,"tIns",45720)/9525,Num(properties,"rIns",91440)/9525,Num(properties,"bIns",45720)/9525);host.Children.Add(text);element=host;
                }
                else if(shape.Name==P+"sp")
                {
                    string preset=(string?)shape.Element(P+"spPr")?.Element(A+"prstGeom")?.Attribute("prst")??"rect";System.Windows.Shapes.Shape figure=preset=="ellipse"?new System.Windows.Shapes.Ellipse():new System.Windows.Shapes.Rectangle();figure.Fill=Color(shape.Element(P+"spPr")?.Element(A+"solidFill"),Brushes.Transparent);figure.Stroke=Color(shape.Element(P+"spPr")?.Element(A+"ln")?.Element(A+"solidFill"),Brushes.Transparent);figure.StrokeThickness=1;element=figure;if(preset is not "ellipse" and not "rect")doc.HasUnsupported=true;
                }
                else if(shape.Name==P+"graphicFrame"&&shape.Descendants(A+"tbl").FirstOrDefault() is XElement table)
                {
                    var grid=new Grid{Background=Brushes.White};var columns=table.Element(A+"tblGrid")?.Elements(A+"gridCol").ToList()??new();foreach(var col in columns)grid.ColumnDefinitions.Add(new ColumnDefinition{Width=new GridLength(Math.Max(1,Num(col,"w",1)),GridUnitType.Star)});int rowIndex=0;
                    foreach(var row in table.Elements(A+"tr")){grid.RowDefinitions.Add(new RowDefinition{Height=new GridLength(Math.Max(1,Num(row,"h",1)),GridUnitType.Star)});int colIndex=0;foreach(var cell in row.Elements(A+"tc")){var text=new TextBlock{Tag=cell,Text=string.Join("\n",cell.Descendants(A+"p").Select(p=>string.Concat(p.Descendants(A+"t").Select(t=>t.Value)))),TextWrapping=TextWrapping.Wrap,Foreground=Color(cell.Element(A+"txBody")?.Descendants(A+"solidFill").FirstOrDefault(),Brushes.Black),FontSize=Num(cell.Descendants(A+"rPr").FirstOrDefault(),"sz",2000)/100*96/72,FontFamily=new FontFamily((string?)cell.Descendants(A+"latin").FirstOrDefault()?.Attribute("typeface")??"Arial"),TextAlignment=((string?)cell.Descendants(A+"pPr").FirstOrDefault()?.Attribute("algn")) switch{"ctr"=>TextAlignment.Center,"r"=>TextAlignment.Right,_=>TextAlignment.Left},Margin=new Thickness(6)};var border=new Border{BorderBrush=Brushes.Gray,BorderThickness=new Thickness(.5),Child=text,Background=Color(cell.Element(A+"tcPr")?.Element(A+"solidFill"),Brushes.White)};Grid.SetRow(border,rowIndex);Grid.SetColumn(border,colIndex++);grid.Children.Add(border);if(cell.Attribute("gridSpan")!=null||cell.Attribute("rowSpan")!=null)doc.HasUnsupported=true;}rowIndex++;}element=grid;
                }
                else if(shape.Name==P+"pic")
                {
                    string? rel=(string?)shape.Descendants(A+"blip").FirstOrDefault()?.Attribute(R+"embed");var map=Rels(part);if(rel!=null&&map.TryGetValue(rel,out var imagePart)&&zip.GetEntry(imagePart) is var entry&&entry!=null&&entry.Length<16_000_000){try{using var zipped=entry.Open();using var input=new MemoryStream();zipped.CopyTo(input);input.Position=0;var bitmap=new BitmapImage();bitmap.BeginInit();bitmap.CacheOption=BitmapCacheOption.OnLoad;bitmap.StreamSource=input;bitmap.EndInit();bitmap.Freeze();element=new Image{Source=bitmap,Stretch=Stretch.Fill};if(shape.Descendants(A+"srcRect").Any())doc.HasUnsupported=true;}catch{doc.HasUnsupported=true;}}else doc.HasUnsupported=true;
                }
                else doc.HasUnsupported=true;
                if(element!=null){element.Tag=shape;element.Width=w;element.Height=h;Canvas.SetLeft(element,x);Canvas.SetTop(element,y);canvas.Children.Add(element);}
            }
            if(slide.Descendants(P+"timing").Any()||master?.Descendants(P+"pic").Any()==true||layout?.Descendants(P+"pic").Any()==true)doc.HasUnsupported=true;doc.Slides.Add(canvas);doc.SlideXml.Add(slide);doc.SlideParts.Add(part);
        }
        if(doc.Slides.Count==0)throw new InvalidDataException("No slides");return doc;
    }
    static double Num(XElement? node,string attribute,double fallback)=>double.TryParse((string?)node?.Attribute(attribute),System.Globalization.NumberStyles.Float,System.Globalization.CultureInfo.InvariantCulture,out double value)&&double.IsFinite(value)?value:fallback;
}
