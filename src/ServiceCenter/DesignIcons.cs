using System.Globalization;
using System.Reflection;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Media;
using System.Windows.Shapes;
using System.Xml;
using System.Xml.Linq;

namespace ServiceCenter;

public sealed partial class MainWindow
{
    static readonly Dictionary<string,XElement> iconSources=new();
    FrameworkElement DesignIcon(string name,double size=18)=>CreateDesignIcon(name,size);
    internal static FrameworkElement CreateDesignIcon(string name,double size=18)
    {
        if(!iconSources.TryGetValue(name,out var svg))
        {
            using var stream=Assembly.GetExecutingAssembly().GetManifestResourceStream("ServiceCenter.Assets.Icons."+name+".svg")??throw new InvalidOperationException("Missing icon: "+name);
            using var reader=XmlReader.Create(stream,new XmlReaderSettings{DtdProcessing=DtdProcessing.Prohibit,XmlResolver=null,MaxCharactersInDocument=100000});
            svg=XDocument.Load(reader).Root!;iconSources[name]=svg;
        }
        var canvas=new Canvas{Width=24,Height=24};
        double N(XElement node,string key)=>double.Parse((string?)node.Attribute(key)??"0",CultureInfo.InvariantCulture);
        foreach(var element in svg.Elements())
        {
            Geometry? geometry=element.Name.LocalName switch
            {
                "path"=>Geometry.Parse((string?)element.Attribute("d")??""),
                "circle"=>new EllipseGeometry(new Point(N(element,"cx"),N(element,"cy")),N(element,"r"),N(element,"r")),
                "rect"=>new RectangleGeometry(new Rect(N(element,"x"),N(element,"y"),N(element,"width"),N(element,"height")),N(element,"rx"),N(element,"rx")),
                "line"=>new LineGeometry(new Point(N(element,"x1"),N(element,"y1")),new Point(N(element,"x2"),N(element,"y2"))),
                _=>null
            };
            if(geometry==null)continue;
            var path=new System.Windows.Shapes.Path{Data=geometry,StrokeThickness=1.75,StrokeStartLineCap=PenLineCap.Round,StrokeEndLineCap=PenLineCap.Round,StrokeLineJoin=PenLineJoin.Round};
            path.SetBinding(name.StartsWith("lucide-")?Shape.StrokeProperty:Shape.FillProperty,new Binding("Foreground"){RelativeSource=new RelativeSource(RelativeSourceMode.FindAncestor,typeof(Control),1)});
            canvas.Children.Add(path);
        }
        return new Viewbox{Width=size,Height=size,Child=canvas,Margin=new Thickness(0,0,8,0),IsHitTestVisible=false};
    }
}
