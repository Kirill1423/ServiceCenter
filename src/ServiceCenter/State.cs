using System.IO;
using System.Text.Json;

namespace ServiceCenter;
public sealed class EditorDraft
{
    public string File {get;set;}="";
    public string? Source {get;set;}
    public DateTime Saved {get;set;}
}
public sealed class MusicPlaylist
{
    public Guid Id {get;set;}=Guid.NewGuid();
    public string Name {get;set;}="";
    public List<string> Tracks {get;set;}=new();
    public override string ToString()=>Name;
}
public sealed record BiblePlace(string Book,int Chapter,int Verse);
public sealed record MaterialVerse(string Reference,string Text);
public sealed class SavedSongQueue
{
    public Guid Id {get;set;}=Guid.NewGuid();
    public string Name {get;set;}="";
    public List<string> Songs {get;set;}=new();
    public Dictionary<string,string> Tracks {get;set;}=new(StringComparer.OrdinalIgnoreCase);
    public override string ToString()=>Name;
}
public sealed class Layout
{
    public bool PixelWidths {get;set;}
    public bool BibleVisible {get;set;}=true;
    public bool QueueVisible {get;set;}=true;
    public bool TelegramVisible {get;set;}=true;
    public bool MaterialsVisible {get;set;}=true;
    public double Bible {get;set;}=22;
    public double Work {get;set;}=37;
    public double Library {get;set;}=17;
    public double Telegram {get;set;}=24;
    public double Bottom {get;set;}=170;
}
public enum MaterialKind { Presentation, Music, Video, Picture, Pdf, YouTube, Scripture, Note, Announcement }

public sealed class MaterialItem
{
    public Guid Id {get;set;}=Guid.NewGuid();
    public MaterialKind Kind {get;set;}
    public string Title {get;set;}="";
    public string Source {get;set;}="";
    public string Body {get;set;}="";
    public string? Translation {get;set;}
    public List<BiblePlace> Places {get;set;}=[];
    public MaterialVerse[]? ReceivedVerses {get;set;}
    public List<Guid> Folders {get;set;}=[];
    public bool Pinned {get;set;}
    public bool Copied {get;set;}
    [System.Text.Json.Serialization.JsonIgnore]
    public string Key=>Kind<=MaterialKind.YouTube?Source:Id.ToString();
}

public sealed class ServiceStep
{
    public Guid Id {get;set;}=Guid.NewGuid();
    public string Title {get;set;}="";
    public string Note {get;set;}="";
    public bool Done {get;set;}
    public List<MaterialItem> Items {get;set;}=[];
    public int Position {get;set;}
}
public sealed class ServicePlan
{
    public Guid Id {get;set;}=Guid.NewGuid();
    public string Name {get;set;}="";
    public bool Template {get;set;}
    public Guid? Current {get;set;}
    public List<ServiceStep> Steps {get;set;}=[];
    public override string ToString()=>Name;
}

public sealed class Category
{
    public Guid Id {get;set;}=Guid.NewGuid();
    public string Name {get;set;}="";
    public bool Deleted {get;set;}
    public Guid? Parent {get;set;}
    public int Icon {get;set;}
    public int Color {get;set;}
    public List<string> MaterialOrder {get;set;}=new();
}
public sealed class AppState
{
    public List<ServicePlan> Plans {get;set;}=[];
    public Guid? ActivePlan {get;set;}
    public bool PlanMode {get;set;}
    public bool ServiceActive {get;set;}
    public DateTime ServiceSavedUtc {get;set;}
    public int ServiceSlide {get;set;}
    public int ServiceSlideCount {get;set;}
    public string? ServiceTitle {get;set;}
    public MaterialItem? ServicePreview {get;set;}
    public string SettingsCategory {get;set;}="general";
    public string CaptionInput {get;set;}="";
    public int CaptionChannel {get;set;}
    public string CaptionModel {get;set;}="tiny";
    public string ComponentParent {get;set;}="";
    public bool PreviewUpdates {get;set;}
    public bool CheckUpdatesAtStartup {get;set;}=true;
    public string SpeechAddress {get;set;}="127.0.0.1";
    public bool VerseSuggestions {get;set;}=true;
    public Guid JarvisThread {get;set;}=Guid.NewGuid();
    public string AssistantModel {get;set;}=Assistant.LocalModel.Default;
    public string AssistantAddress {get;set;}="127.0.0.1";
    public int AssistantPort {get;set;}=47633;
    public int SpeechPort {get;set;}=47631;
    public bool PhoneLocked {get;set;}
    public bool ComparisonPrimary {get;set;}=true;
    public bool Standalone {get;set;}
    public string ComputerName {get;set;}="";
    public bool AutoSelectOutput {get;set;}=true;
    public string ComparisonAddress {get;set;}="";
    public int ComparisonPort {get;set;}=47632;
    public bool SendPairedSongs {get;set;}=true;
    public Guid? IncomingFolder {get;set;}
    public string BibleReferenceKey {get;set;}="F4";
    public string BibleQueryKey {get;set;}="F3";
    public bool BibleExactPhrase {get;set;}
    public bool TelegramAutoConnect {get;set;}
    public bool TelegramNotifications {get;set;}=true;
    public List<long> TelegramSongChats {get;set;}=new();
    public List<MusicPlaylist> MusicPlaylists {get;set;}=new();
    public Guid? MusicPlaylistId {get;set;}
    public Dictionary<string,string> SongTracks {get;set;}=new(StringComparer.OrdinalIgnoreCase);
    public string? MusicTrack {get;set;}
    public string MusicRepeat {get;set;}="none";
    public bool MusicPlaylistsExpanded {get;set;}
    public bool MusicShuffle {get;set;}
    public int Schema {get;set;}=1;
    public string Language {get;set;}="ru";
    public string Theme {get;set;}="dark";
    public string Accent {get;set;}="#73C8B6";
    public double FontSize {get;set;}=14;
    public int NotesFontSize {get;set;}=16;
    public int NotesHeight {get;set;}=104;
    public int CacheLimitMb {get;set;}=2048;
    public bool PrepareLibrary {get;set;}=true;
    public Dictionary<string,int> OpenCounts {get;set;}=new(StringComparer.OrdinalIgnoreCase);
    public double Width {get;set;}=1500;
    public double Height {get;set;}=900;
    public double Left {get;set;}=50;
    public double Top {get;set;}=50;
    public string WindowState {get;set;}="Maximized";
    public bool CleanExit {get;set;}=true;
    public bool AutoStart {get;set;}
    public string Mode {get;set;}="presenter";
    public Dictionary<string,Layout> Layouts {get;set;}=new();
    public List<string> History {get;set;}=new();
    public List<MaterialItem> Materials {get;set;}=new();
    public List<string> MaterialOrder {get;set;}=new();
    public string? MaterialDirectory {get;set;}
    public List<Category> Categories {get;set;}=new();
    public string SaveKey {get;set;}="Ctrl+S";
    public string SettingsKey {get;set;}="Ctrl+OemComma";
    public string HistoryKey {get;set;}="Ctrl+H";
    public List<string> Roots {get;set;}=new();
    public List<string> SongQueue {get;set;}=new();
    public List<string> VideoPlaylist {get;set;}=new();
    public bool VideoCompatibility {get;set;}
    public int VideoIndex {get;set;}=-1;
    public List<SavedSongQueue> SavedQueues {get;set;}=new();
    public Guid? SavedQueueId {get;set;}
    public string? OpenSong {get;set;}
    public string OpenKey {get;set;}="Ctrl+O";
    public string QueueAddKey {get;set;}="Ctrl+Enter";
    public string QueueUpKey {get;set;}="Alt+Up";
    public string QueueDownKey {get;set;}="Alt+Down";
    public string OutputDevice {get;set;}="";
    public List<SongTemplate> SongTemplates {get;set;}=[];
    public Guid HallTemplate {get;set;}
    public Guid KeyTemplate {get;set;}
    public string? SongExportDirectory {get;set;}
    public List<ProjectionProfile> ProjectionProfiles {get;set;}=[];
    public Guid? ProjectionProfileId {get;set;}
    [System.Text.Json.Serialization.JsonIgnore]
    public ProjectionProfile ActiveProjection=>ProjectionProfiles.FirstOrDefault(p=>p.Id==ProjectionProfileId)??ProjectionProfile.Original(this).Normalize();
    public string OutputColor {get;set;}="#000000";
    public string? OutputImage {get;set;}
    public string SendKey {get;set;}="F5";
    public string ClearKey {get;set;}="F6";
    public string NextKey {get;set;}="Right";
    public string PreviousKey {get;set;}="Left";
    public string? ActiveDraft {get;set;}
    public List<EditorDraft> Drafts {get;set;}=new();
    public string? BiblePrimary {get;set;}
    public string? BibleSecondary {get;set;}
    public string BibleBook {get;set;}="10";
    public int BibleChapter {get;set;}=1;
    public double BibleBookFraction {get;set;}=.31;
    public double BibleChapterFraction {get;set;}=.15;
    public List<int> BibleSelected {get;set;}=new(){1};
    public bool BibleParallel {get;set;}=true;
    public bool BibleOutputParallel {get;set;}
    public string BibleFont {get;set;}="Arial";
    public double BibleFontSize {get;set;}=64;
    public string BibleTextColor {get;set;}="#FFF1F7";
    public string BibleBackground {get;set;}="#233339";
    public string BibleAlignment {get;set;}="Left";
    public int OverviewWidth {get;set;}=340;
    public bool InterfaceMotion {get;set;}=true;
    public int InterfaceMotionMs {get;set;}=200;
    public bool BibleMotion {get;set;}=true;
    public int BibleMotionMs {get;set;}=200;
    public bool SlidesMotion {get;set;}=true;
    public int SlidesMotionMs {get;set;}=200;
    public bool TelegramMotion {get;set;}=true;
    public int TelegramMotionMs {get;set;}=200;
    public bool BiblePreviewActive {get;set;}
    public List<BiblePlace> BibleSelection {get;set;}=new();
}
public sealed class StateStore
{
    public string DirectoryPath {get;}
    public string FilePath => Path.Combine(DirectoryPath,"state.json");
    public bool IsFirstRun=>!File.Exists(FilePath)&&!File.Exists(FilePath+".bak");
    public bool Recovered {get;private set;}
    public string Notice {get;private set;}="";
    readonly JsonSerializerOptions options=new(){WriteIndented=true};
    public StateStore(string directory){DirectoryPath=directory;Directory.CreateDirectory(directory);}
    public AppState Load()
    {
        foreach(var path in new[]{FilePath,FilePath+".bak"})
        {
            if(!File.Exists(path))continue;
            try {
                var s=JsonSerializer.Deserialize<AppState>(File.ReadAllText(path),options)??throw new InvalidDataException();
                if(s.Schema!=1)throw new InvalidDataException("Unsupported state version");
                s.ComputerName=string.IsNullOrWhiteSpace(s.ComputerName)?Environment.MachineName:s.ComputerName.Trim();
                s.OutputDevice??="";
                s.FontSize=Math.Clamp(s.FontSize,12,22);s.Width=Math.Clamp(s.Width,1000,7680);s.Height=Math.Clamp(s.Height,650,4320);
                s.History=(s.History??new()).TakeLast(100).ToList();
                s.Categories??=new();s.Layouts??=new();
                s.Materials??=new();s.MaterialOrder??=new();
                s.Plans=(s.Plans??[]).Where(p=>p!=null&&!string.IsNullOrWhiteSpace(p.Name)).DistinctBy(p=>p.Id).ToList();
                foreach(var plan in s.Plans)
                {
                    plan.Steps=(plan.Steps??[]).Where(step=>step!=null&&!string.IsNullOrWhiteSpace(step.Title)).DistinctBy(step=>step.Id).ToList();
                    foreach(var step in plan.Steps)
                    {
                        step.Note??="";
                        step.Items=(step.Items??[]).Where(m=>m!=null&&Enum.IsDefined(m.Kind)&&!string.IsNullOrWhiteSpace(m.Title)).ToList();
                        foreach(var m in step.Items){m.Places??=[];m.Source??="";m.Body??="";}
                        step.Position=Math.Clamp(step.Position,0,Math.Max(0,step.Items.Count-1));
                    }
                    if(!plan.Steps.Any(step=>step.Id==plan.Current))plan.Current=null;
                }
                if(!s.Plans.Any(p=>p.Id==s.ActivePlan&&!p.Template))s.ActivePlan=s.Plans.FirstOrDefault(p=>!p.Template)?.Id;
                foreach(var c in s.Categories)c.MaterialOrder??=new();
                foreach(var item in s.Materials){item.Folders??=new();item.Places??=new();}
                if(s.Mode is "editor" or "browser")s.Mode="presenter";s.Layouts.Remove("editor");
                s.Roots??=new();s.SongQueue??=new();s.TelegramSongChats=(s.TelegramSongChats??new()).Distinct().ToList();
                s.SavedQueues=(s.SavedQueues??new()).Where(q=>q!=null).ToList();
                foreach(var queue in s.SavedQueues){queue.Songs=(queue.Songs??new()).Where(p=>!string.IsNullOrWhiteSpace(p)).ToList();queue.Tracks=new Dictionary<string,string>(queue.Tracks??new(),StringComparer.OrdinalIgnoreCase);}
                if(!s.SavedQueues.Any(q=>q.Id==s.SavedQueueId))s.SavedQueueId=null;
                s.Drafts??=new();
                s.BibleSelected??=new(){1};s.BibleChapter=Math.Clamp(s.BibleChapter,1,200);s.BibleFontSize=double.IsFinite(s.BibleFontSize)?Math.Clamp(s.BibleFontSize,40,110):64;
                s.BibleSelection??=new();
                s.MusicPlaylists=(s.MusicPlaylists??new()).Where(p=>p!=null).ToList();
                foreach(var playlist in s.MusicPlaylists){playlist.Tracks=(playlist.Tracks??new()).Where(p=>!string.IsNullOrWhiteSpace(p)).ToList();}
                s.SongTracks=new Dictionary<string,string>(s.SongTracks??new(),StringComparer.OrdinalIgnoreCase);
                if(s.MusicRepeat is not ("none" or "one" or "all"))s.MusicRepeat="none";
                foreach(var key in s.Layouts.Keys.ToList()){var l=s.Layouts[key];if(l==null||!double.IsFinite(l.Bible)||l.Bible<=0||!double.IsFinite(l.Work)||l.Work<=0||!double.IsFinite(l.Library)||l.Library<=0||!double.IsFinite(l.Telegram)||l.Telegram<=0||!double.IsFinite(l.Bottom))s.Layouts[key]=new Layout();}
                if(!double.IsFinite(s.FontSize))s.FontSize=14;
                s.NotesFontSize=Math.Clamp(s.NotesFontSize,12,36);
                s.NotesHeight=Math.Clamp(s.NotesHeight,88,320);
                if(s.CacheLimitMb is not (256 or 512 or 1024 or 2048 or 4096 or 8192 or 16384))s.CacheLimitMb=2048;
                s.OpenCounts=(s.OpenCounts??new()).Where(pair=>pair.Value>0).OrderByDescending(pair=>pair.Value).Take(256)
                    .DistinctBy(pair=>pair.Key,StringComparer.OrdinalIgnoreCase).ToDictionary(pair=>pair.Key,pair=>Math.Min(1_000_000,pair.Value),StringComparer.OrdinalIgnoreCase);
                if(!Assistant.LocalModel.Valid(s.AssistantModel))s.AssistantModel=Assistant.LocalModel.Default;
                s.AssistantAddress??="127.0.0.1";if(s.AssistantPort<1024||s.AssistantPort>65535)s.AssistantPort=47633;
                s.SpeechAddress??="127.0.0.1";if(s.SpeechPort<1024||s.SpeechPort>65535)s.SpeechPort=47631;
                ProjectionProfile.Initialize(s);SongTemplate.Init(s);
                Recovered=!s.CleanExit||path!=FilePath;
                if(path!=FilePath)Notice="backup";
                return s;
            }catch(Exception ex) when(ex is JsonException or IOException or InvalidDataException){Notice="corrupt";}
        }
        var fresh=new AppState{ComputerName=Environment.MachineName,Categories=new(){new(){Name="Расписание"},new(){Name="Воскресная школа"},new(){Name="Причастие"},new(){Name="Объявления"}}};
        ProjectionProfile.Initialize(fresh);SongTemplate.Init(fresh);fresh.ProjectionProfiles[1].Activate(fresh);return fresh;
    }
    public void Save(AppState s)
    {
        string temp=FilePath+".tmp";
        byte[] bytes=JsonSerializer.SerializeToUtf8Bytes(s,options);
        using(var stream=new FileStream(temp,FileMode.Create,FileAccess.Write,FileShare.None,4096,FileOptions.WriteThrough)){stream.Write(bytes);stream.Flush(true);}
        if(File.Exists(FilePath))File.Replace(temp,FilePath,FilePath+".bak");else File.Move(temp,FilePath);
    }
}
