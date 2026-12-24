using System.Globalization;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Reflection;

namespace ServiceCenter;

// Use identical text metrics for the preview, projection and exported slides.
public sealed class BibleVerseText : FrameworkElement
{
    public string Text {get;}
    public double FontSize {get;}
    internal string FontName {get;}
    readonly FormattedText formatted;
    readonly Brush fill;
    readonly Pen? outline;
    public double TextHeight=>formatted.Height;
    public int Lines=>formatted.LineHeight>0?(int)Math.Round(formatted.Height/formatted.LineHeight):0;
    public BibleVerseText(string text,FontFamily font,double size,double width,Brush fill)
        :this(text,font,size,width,fill,new ProjectionProfile(),false){}
    internal BibleVerseText(string text,FontFamily font,double size,double width,Brush fill,ProjectionProfile profile,bool caption)
    {
        Text=text;FontSize=size;FontName=font.Source;Width=width;this.fill=fill;
        formatted=MeasureText(text,font,size,width,profile,caption);
        Height=formatted.Height+8;
        if(profile.Stroke>0)outline=new Pen(BibleSlides.Paint(profile.StrokeColor),Math.Min(12,size*profile.Stroke/100)){LineJoin=PenLineJoin.Round};
        if(profile.Shadow)Effect=new System.Windows.Media.Effects.DropShadowEffect{BlurRadius=6,ShadowDepth=4,Opacity=.88};
    }
    internal static FormattedText MeasureText(string text,FontFamily font,double size,double width,ProjectionProfile p,bool caption)
    {
        var f=new FormattedText(text,CultureInfo.CurrentUICulture,FlowDirection.LeftToRight,
            new Typeface(font,FontStyles.Normal,p.Bold?FontWeights.Bold:FontWeights.Normal,FontStretches.Normal),size,Brushes.White,1)
            {MaxTextWidth=width-12,TextAlignment=p.Alignment switch{"Left"=>TextAlignment.Left,"Right"=>TextAlignment.Right,_=>TextAlignment.Center}};
        if(caption||p.Spacing!=100)f.LineHeight=font.LineSpacing*size*p.Spacing/100;
        return f;
    }
    protected override void OnRender(DrawingContext context)
    {
        var geometry=formatted.BuildGeometry(new Point(6,4));
        var bounds=geometry.Bounds;
        if(bounds.IsEmpty)return;
        context.PushTransform(new TranslateTransform(0,Height/2-bounds.Top-bounds.Height/2));
        if(outline!=null)context.DrawGeometry(null,outline,geometry);
        context.DrawGeometry(fill,null,geometry);
        context.Pop();
    }
}

public static class BibleSlides
{
    internal static Brush Paint(string hex)=>new SolidColorBrush((Color)ColorConverter.ConvertFromString(hex));
    static readonly Dictionary<string,(DateTime Changed,BitmapSource Image)> pictures=new(StringComparer.OrdinalIgnoreCase);
    internal static BitmapSource? Picture(string? path)
    {
        if(string.IsNullOrEmpty(path)||!File.Exists(path))return null;
        try
        {
            var changed=File.GetLastWriteTimeUtc(path);
            if(pictures.TryGetValue(path,out var known)&&known.Changed==changed)return known.Image;
            using var file=File.OpenRead(path);
            var image=new BitmapImage();image.BeginInit();image.CacheOption=BitmapCacheOption.OnLoad;
            image.DecodePixelWidth=1920;image.StreamSource=file;image.EndInit();image.Freeze();
            if(pictures.Count>=3)pictures.Clear();
            pictures[path]=(changed,image);return image;
        }
        catch(Exception ex)when(ex is IOException or NotSupportedException or ArgumentException or InvalidOperationException or UnauthorizedAccessException or System.Runtime.InteropServices.COMException){return null;}
    }
    internal static Brush Background(ProjectionProfile p)
    {
        if(!p.LowerThird&&Picture(p.BackgroundImage) is {} image)return new ImageBrush(image){Stretch=Stretch.UniformToFill};
        if(!p.LowerThird&&p.Gradient)return new LinearGradientBrush((Color)ColorConverter.ConvertFromString(p.Background),(Color)ColorConverter.ConvertFromString(p.GradientEnd),90);
        return Paint(p.Background);
    }
    static Canvas Page(Brush background,string reference)=>new(){Width=1920,Height=1080,Background=background,ClipToBounds=true,Tag=reference};
    static BibleVerseText Fit(string text,ProjectionProfile p,double width,double height,bool caption,bool song=false)
    {
        var font=new FontFamily(p.Font);
        double high=caption?p.CaptionSize:song||p.AutoSize?p.MaxSize:p.Size,low=0;
        int lines=2;
        if(caption&&!text.Contains('\n'))
        {
            // Keep a short verse on one line instead of wrapping only its last word.
            var single=BibleVerseText.MeasureText(text,font,high*.8,width,p,true);
            if(single.Height<=single.LineHeight+.1)lines=1;
        }
        bool Fits(double size)
        {
            var f=BibleVerseText.MeasureText(text,font,size,width,p,caption);
            return f.Height+8<=height&&(!caption||f.Height<=lines*f.LineHeight+.1);
        }
        if(Fits(high))low=high;
        else for(int i=0;i<19;i++)
        {
            double middle=(low+high)/2;
            if(Fits(middle))low=middle;else high=middle;
        }
        return new BibleVerseText(text,font,Math.Max(.001,low),width,Paint(p.Foreground),p,caption);
    }
    static void Put(Canvas canvas,FrameworkElement item,double left,double top)
    {
        Canvas.SetLeft(item,left);Canvas.SetTop(item,top);canvas.Children.Add(item);
    }
    static Canvas Caption(string value,string reference,ProjectionProfile p,Brush background)
    {
        var canvas=Page(background,reference);
        double height=Math.Round(1080*p.BandHeight/100d);
        if(string.IsNullOrWhiteSpace(value))return canvas;
        Put(canvas,new Border{Tag="CaptionBand",Background=Paint(p.BandColor),Opacity=p.BandOpacity/100d,Width=1920,Height=height},0,1080-height);
        var text=Fit(value,p,1920-2*p.Side,height-2*Math.Min(p.CaptionPadding,height/4),true);
        text.Tag=value;
        Put(canvas,text,p.Side,1080-(height+text.Height)/2);
        return canvas;
    }
    internal static string Flat(string text)=>string.Join(" ",text.Split((char[]?)null,StringSplitOptions.RemoveEmptyEntries));
    internal static Canvas Song(string lyrics,ProjectionProfile profile,Brush? shared=null)
    {
        var lower=profile.Songs=="lower";
        var p=profile with{LowerThird=lower,Font=profile.SongFont??profile.Font};
        var background=shared??Background(p);
        if(lower)
        {
            var lines=lyrics.Split('\n',StringSplitOptions.TrimEntries|StringSplitOptions.RemoveEmptyEntries);
            return Caption(lines.Length>2?Flat(lyrics):string.Join("\n",lines),"",p,background);
        }
        var canvas=Page(background,"");
        if(!string.IsNullOrWhiteSpace(lyrics))
        {
            var block=Fit(lyrics,p,1920-p.Side*2,1080-p.Vertical*2,false,true);
            Put(canvas,block,p.Side,(1080-block.Height)/2);
        }
        return canvas;
    }
    public static PresenterDocument Create(IReadOnlyList<BibleRow> rows,BibleTranslation primary,BibleTranslation? secondary,AppState settings)
        =>Render(rows,primary,secondary,settings.ActiveProjection,settings.BibleParallel&&settings.BibleOutputParallel);
    internal static PresenterDocument Render(IReadOnlyList<BibleRow> rows,BibleTranslation primary,BibleTranslation? secondary,ProjectionProfile p,bool parallel)
    {
        var document=new PresenterDocument();
        parallel=parallel&&secondary!=null&&!p.LowerThird;
        var font=new FontFamily(p.Font);
        var back=Background(p);
        var book=!p.LowerThird&&p.Book?Picture(p.BookImage)??Photograph():null;
        double width=parallel?960-p.Side-32:1920-2*p.Side;
        double top=Math.Max(p.Vertical,parallel?90:0);
        double bottom=(p.Decoration||p.Book||p.Citation?938:1080)-p.Vertical;
        double height=bottom-top;
        foreach(var row in rows)
        {
            if(string.IsNullOrWhiteSpace(row.Primary))
            {
                if(rows.Any(v=>v.Verse.Book==row.Verse.Book&&v.Verse.Chapter==row.Verse.Chapter&&v.Verse.Number<row.Verse.Number&&v.Primary!=""))continue;
                throw new InvalidOperationException("Выберите пустой стих вместе с предыдущим стихом / Оберіть порожній вірш разом із попереднім.");
            }
            if(p.LowerThird)
            {
                document.Slides.Add(Caption(row.Verse.Number+". "+Flat(row.Primary),row.Reference,p,back));
                continue;
            }
            var first=Split(row.Primary,font,p,width,height,row.Verse.Number);
            var second=parallel?Split(row.Secondary,font,p,width,height,row.Verse.Number):new List<string>();
            int count=Math.Max(first.Count,second.Count);
            for(int page=0;page<count;page++)
            {
                var canvas=Page(back,row.Reference);
                Decorate(canvas,p,book);
                void Body(string text,double left,string translation)
                {
                    var block=Fit(row.Verse.Number+". "+text,p,width,height,false);
                    block.Tag=text;
                    Put(canvas,block,left,top+Math.Max(0,(height-block.Height)/2));
                    if(parallel)Label(canvas,translation,left,34,width,32);
                }
                if(page<first.Count)Body(first[page],p.Side,primary.ShortName);
                if(parallel&&page<second.Count)Body(second[page],992,secondary!.ShortName);
                if(p.Citation)Reference(canvas,row.Reference+(count>1?$" · {page+1}/{count}":""),p);
                document.Slides.Add(canvas);
            }
        }
        return document;
    }
    static BitmapSource? photograph;
    static BitmapSource Photograph()
    {
        if(photograph!=null)return photograph;
        using var stream=Assembly.GetExecutingAssembly().GetManifestResourceStream("ServiceCenter.Assets.bible-transparent.png")??throw new InvalidOperationException("Bible photograph resource is unavailable.");
        var image=new BitmapImage();image.BeginInit();image.CacheOption=BitmapCacheOption.OnLoad;image.StreamSource=stream;image.EndInit();image.Freeze();return photograph=image;
    }
    static void Label(Canvas canvas, string value, double left, double top, double width, double size)
    {
        var text = new TextBlock { Text = value, Width = width, FontSize = size, Foreground = Brushes.Ivory, TextAlignment = TextAlignment.Center };
        Canvas.SetLeft(text, left); Canvas.SetTop(text, top); canvas.Children.Add(text);
    }
    static void Reference(Canvas canvas,string value,ProjectionProfile p)
    {
        var typeface=new Typeface(new FontFamily(p.CitationFont),p.Italic?FontStyles.Italic:FontStyles.Normal,FontWeights.Bold,FontStretches.Normal);
        var text=new FormattedText(value,CultureInfo.CurrentUICulture,FlowDirection.LeftToRight,typeface,p.CitationSize,Brushes.White,1);
        if(p.Underline)text.SetTextDecorations(TextDecorations.Underline);
        var geometry=text.BuildGeometry(new Point(0,0));
        var bounds=geometry.Bounds;
        if(bounds.IsEmpty)return;
        double scale=Math.Min(1,Math.Min(1240/bounds.Width,90/bounds.Height));
        double horizontal=Math.Min(1240/bounds.Width,scale*1.075);
        geometry.Transform=new MatrixTransform(horizontal,0,0,scale,1792-bounds.Right*horizontal,1005-(bounds.Top+bounds.Height/2)*scale);
        var footer=new System.Windows.Shapes.Path{Data=geometry,Tag="BibleReference",ToolTip=value,
            Stroke=new SolidColorBrush(Color.FromRgb(11,55,19)),StrokeThickness=2,StrokeLineJoin=PenLineJoin.Round,
            Fill=Paint(p.CitationColor)};
        footer.Effect=new System.Windows.Media.Effects.DropShadowEffect{BlurRadius=5,ShadowDepth=4,Opacity=.95};
        canvas.Children.Add(footer);
    }
    static void Decorate(Canvas canvas,ProjectionProfile p,BitmapSource? book)
    {
        static LinearGradientBrush Vertical(params (double offset, uint argb)[] stops)
        {
            var brush=new LinearGradientBrush{StartPoint=new Point(0,0),EndPoint=new Point(0,1)};
            foreach(var (offset,c) in stops)
                brush.GradientStops.Add(new GradientStop(Color.FromArgb((byte)(c>>24),(byte)(c>>16),(byte)(c>>8),(byte)c),offset));
            brush.Freeze();return brush;
        }
        var fade=new LinearGradientBrush{StartPoint=new Point(0,0),EndPoint=new Point(1,0)};
        fade.GradientStops.Add(new GradientStop(Colors.Transparent,0));
        fade.GradientStops.Add(new GradientStop(Colors.White,.088));
        fade.GradientStops.Add(new GradientStop(Colors.White,.912));
        fade.GradientStops.Add(new GradientStop(Colors.Transparent,1));
        fade.Freeze();
        void Bar(double top,double height,Brush brush)
        {
            var border=new Border{Width=1872,Height=height,Background=brush,OpacityMask=fade};
            Canvas.SetLeft(border,24);Canvas.SetTop(border,top);canvas.Children.Add(border);
        }
        if(p.Decoration)
        {
            var gold=Vertical((0,0x00B79739),(.35,0x32B79739),(.45,0xB0B79739),(.5,0xFFCCAD50),
                (.55,0xB0B79739),(.65,0x32B79739),(1,0x00B79739));
            Bar(19,20,gold);Bar(915,20,gold);
            Bar(950,108,Vertical((0,0xFF6A6C69),(.035,0xFFF8FAF9),(.073,0xFFA0B6A5),
                (.12,0xFF143B1E),(.47,0xFF10471E),(.88,0xFF0F361A),(.933,0xFF99B39D),
                (.97,0xFFF1F3F2),(1,0xFF656E69)));
        }
        if(book==null)return;
        var photo=new Image{Source=book,Width=p.BookWidth,Height=Math.Min(136,p.BookWidth*136d/372),Stretch=p.BookImage==null?Stretch.Fill:Stretch.Uniform,Tag="BiblePhoto",
            Effect=new System.Windows.Media.Effects.DropShadowEffect{BlurRadius=6,ShadowDepth=4,Opacity=.95}};
        RenderOptions.SetBitmapScalingMode(photo,BitmapScalingMode.HighQuality);
        Canvas.SetLeft(photo,114);Canvas.SetTop(photo,999-photo.Height/2);canvas.Children.Add(photo);
    }
    static List<string> Split(string text, FontFamily font, ProjectionProfile p, double width, double height, int verse)
    {
        if (text == "") return new() { "—" };
        var words = text.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
        var pages = new List<string>();
        int position = 0;
        while (position < words.Length)
        {
            int low = 1, high = words.Length - position, best = 1;
            while (low <= high)
            {
                int take = (low + high) / 2;
                var value = verse + ". " + string.Join(" ", words, position, take);
                if (BibleVerseText.MeasureText(value,font,p.Size,width,p,false).Height+8<=height) { best = take; low = take + 1; }
                else high = take - 1;
            }
            pages.Add(string.Join(" ", words, position, best));
            position += best;
        }
        return pages;
    }
}
