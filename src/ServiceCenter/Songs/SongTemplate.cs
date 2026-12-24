// SPDX-License-Identifier: GPL-3.0-only
namespace ServiceCenter;

// Settings contain only names and local file references, never the text of a draft song.
public sealed record SongTemplate
{
    public Guid Id {get;init;}=Guid.NewGuid();
    public string Name {get;init;}="";
    public bool Key {get;init;}
    public string? Sample {get;init;}
    public int Page {get;init;}=1;
    public int Lines {get;init;}=4;
    public string Font {get;init;}="Arial";
    public bool OverrideSampleFont {get;init;}
    public int Points {get;init;}=72;
    public string Background {get;init;}="#000000";
    public string Foreground {get;init;}="#FFFFFF";
    public int Band {get;init;}=23;
    public int Opacity {get;init;}=60;
    public static SongTemplate Default(bool key,bool uk=false)=>key
        ?new(){Name="Хромакей",Key=true,Lines=2,Points=54,Background="#00B050"}
        :new(){Name=uk?"Зала":"Зал"};
    public override string ToString()=>Name;
    public static void Init(AppState state)
    {
        var templates=(state.SongTemplates??[]).OfType<SongTemplate>()
            .Where(x=>x.Id!=Guid.Empty&&!string.IsNullOrWhiteSpace(x.Name)&&x.Lines>=1&&x.Lines<=(x.Key?2:12)&&x.Page is >=1 and <=500&&
                x.Points is >=10 and <=180&&x.Band is >=12 and <=45&&x.Opacity is >=0 and <=100&&
                ProjectionProfile.ValidFont(x.Font)&&ProjectionProfile.IsColor(x.Foreground)&&ProjectionProfile.IsColor(x.Background))
            .DistinctBy(x=>x.Id).ToList();
        foreach(bool key in new[]{false,true})
        {
            if(templates.Any(t=>t.Key==key&&t.Sample==null))continue;
            var preset=Default(key,state.Language=="uk");
            string name=preset.Name;
            for(int suffix=2;templates.Any(t=>t.Key==key&&t.Name.Equals(name,StringComparison.OrdinalIgnoreCase));suffix++)
                name=preset.Name+" ("+suffix+")";
            templates.Add(preset with{Name=name});
        }
        state.SongTemplates=templates;
        if(!templates.Any(t=>!t.Key&&t.Id==state.HallTemplate))state.HallTemplate=templates.First(t=>!t.Key).Id;
        if(!templates.Any(t=>t.Key&&t.Id==state.KeyTemplate))state.KeyTemplate=templates.First(t=>t.Key).Id;
    }
}
