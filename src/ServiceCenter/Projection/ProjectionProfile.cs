// SPDX-License-Identifier: GPL-3.0-only
namespace ServiceCenter;

// These settings belong to this machine. They are never sent to a comparison peer.
public sealed record ProjectionProfile
{
    public Guid Id {get;set;}=Guid.NewGuid();
    public string Name {get;set;}="";
    public bool LowerThird {get;set;}
    public string Songs {get;set;}="original";
    public string Background {get;set;}="#000000";
    public string? BackgroundImage {get;set;}
    public bool Gradient {get;set;}
    public string GradientEnd {get;set;}="#133F34";
    public string IdleColor {get;set;}="#000000";
    public string? IdleImage {get;set;}
    public string Font {get;set;}="Arial";
    // Profiles created before separate song typography inherit the old face once.
    public string? SongFont {get;set;}
    public int Size {get;set;}=64;
    public int MaxSize {get;set;}=720;
    public bool AutoSize {get;set;}=true;
    public string Foreground {get;set;}="#FFF1F7";
    public bool Bold {get;set;}=true;
    public int Stroke {get;set;}=4;
    public string StrokeColor {get;set;}="#0D4E0F";
    public bool Shadow {get;set;}
    public int Spacing {get;set;}=100;
    public string Alignment {get;set;}="Center";
    public int Side {get;set;}=74;
    public int Vertical {get;set;}=100;
    public bool Decoration {get;set;}=true;
    public bool Citation {get;set;}=true;
    public string CitationFont {get;set;}="Monotype Corsiva, Segoe Script, Georgia";
    public string CitationColor {get;set;}="#F0F3EC";
    public int CitationSize {get;set;}=112;
    public bool Italic {get;set;}=true;
    public bool Underline {get;set;}=true;
    public bool Book {get;set;}=true;
    public string? BookImage {get;set;}
    public int BookWidth {get;set;}=372;
    public int BandHeight {get;set;}=23;
    public int BandOpacity {get;set;}=67;
    public string BandColor {get;set;}="#000000";
    public int CaptionSize {get;set;}=90;
    public int CaptionPadding {get;set;}=16;

    public static ProjectionProfile Hall(bool uk=false)=>new(){Name=uk?"Зала":"Зал",Songs="large",Foreground="#FFFFFF"};
    public static ProjectionProfile Chroma()=>new(){
        Name="Хромакей",LowerThird=true,Songs="lower",Background="#00B050",IdleColor="#00B050",
        StrokeColor="#000000",Foreground="#FFFFFF",Shadow=true,Stroke=6,Side=56};
    public static ProjectionProfile Original(AppState s)=>new(){
        Name=s.Language=="uk"?"Оригінал":"Оригинал",IdleColor=s.OutputColor,IdleImage=s.OutputImage,
        Font=s.BibleFont,Size=(int)Math.Round(s.BibleFontSize),Foreground=s.BibleTextColor};
    public static bool IsColor(string? color)=>color is {Length:7}&&color[0]=='#'&&color.Skip(1).All(char.IsAsciiHexDigit);
    static string Color(string? value,string fallback)=>IsColor(value)?value!:fallback;
    public static bool ValidFont(string? name)=>!string.IsNullOrWhiteSpace(name)&&name.Length<=160&&name.IndexOfAny(['/', '\\', ':', '#','\0'])<0;
    public ProjectionProfile Normalize()
    {
        var p=this with{
            Id=Id==Guid.Empty?Guid.NewGuid():Id,
            Name=string.IsNullOrWhiteSpace(Name)?"Профиль":Name.Trim(),
            Background=Color(Background,LowerThird?"#00B050":"#000000"),GradientEnd=Color(GradientEnd,"#133F34"),
            Foreground=Color(Foreground,"#FFFFFF"),IdleColor=Color(IdleColor,"#000000"),
            StrokeColor=Color(StrokeColor,"#000000"),CitationColor=Color(CitationColor,"#FFFFFF"),BandColor=Color(BandColor,"#000000"),
            SongFont=ValidFont(SongFont)?SongFont:ValidFont(Font)?Font:"Arial",
            Font=ValidFont(Font)?Font:"Arial",CitationFont=ValidFont(CitationFont)?CitationFont:"Georgia",
            Size=Math.Clamp(Size,18,180),MaxSize=Math.Clamp(MaxSize,18,720),CitationSize=Math.Clamp(CitationSize,20,160),
            Spacing=Math.Clamp(Spacing,90,180),Stroke=Math.Clamp(Stroke,0,15),Side=Math.Clamp(Side,12,320),
            Vertical=Math.Clamp(Vertical,40,260),BookWidth=Math.Clamp(BookWidth,100,420),
            Alignment=Alignment is "Left" or "Right"?Alignment:"Center",
            Songs=Songs is "large" or "lower"?Songs:"original",
            BandHeight=Math.Clamp(BandHeight,12,45),BandOpacity=Math.Clamp(BandOpacity,0,100),CaptionSize=Math.Clamp(CaptionSize,20,160),
            CaptionPadding=Math.Clamp(CaptionPadding,4,54)
        };
        p.MaxSize=Math.Max(p.MaxSize,p.Size);
        if(p.LowerThird){p.IdleColor=p.Background;p.IdleImage=null;}
        return p;
    }
    public static void Initialize(AppState s)
    {
        var uk=s.Language=="uk";
        s.ProjectionProfiles=(s.ProjectionProfiles??[]).OfType<ProjectionProfile>().Select(p=>p.Normalize()).DistinctBy(p=>p.Id).ToList();
        if(s.ProjectionProfiles.Count==0)
            s.ProjectionProfiles=[Original(s).Normalize(),Hall(uk).Normalize(),Chroma().Normalize()];
        var active=s.ProjectionProfiles.FirstOrDefault(p=>p.Id==s.ProjectionProfileId)??s.ProjectionProfiles[0];
        active.Activate(s);
    }
    public void Activate(AppState s)
    {
        s.ProjectionProfileId=Id;s.OutputColor=LowerThird?Background:IdleColor;s.OutputImage=LowerThird?null:IdleImage;
        s.BibleFont=Font;s.BibleTextColor=Foreground;s.BibleFontSize=Size;
    }
    public override string ToString()=>Name;
}
