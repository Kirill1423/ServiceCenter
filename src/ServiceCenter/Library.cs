using Microsoft.Data.Sqlite;
using System.IO;
using System.IO.Compression;
using System.Text;
using System.Text.RegularExpressions;
using System.Xml;
using System.Xml.Linq;

namespace ServiceCenter;
public sealed record Song(string Path,string Title,string Text,string Warning,bool Missing,bool Deleted,double Score=0)
{
    public bool IsTelegramResult=>Path.StartsWith("tg:",StringComparison.Ordinal);
    public PreparationBadge? Preparation {get;init;}
    public bool Active {get;init;}
    public string QueueNote {get;init;}="";
    public QueueFileChoice? SendChoice {get;init;}
    public bool Preferred {get;init;}
    public string Display => (Preferred?"★  ":"")+Title+(Missing?"  ⚠ Файл не найден / Файл не знайдено":"");
    public override string ToString()=>Display;
}
public sealed partial class LibraryService:IDisposable
{
    readonly string connectionString;
    readonly object gate=new();
    readonly SemaphoreSlim scanner=new(1);
    volatile bool paused;
    internal void PauseIndexing(bool value)
    {
        if(paused==value)return;
        paused=value;
        if(!value)Trigger();
    }
    readonly List<FileSystemWatcher> watchers=new();
    readonly System.Threading.Timer debounce;
    readonly System.Threading.Timer reconcile;
    string[] roots=Array.Empty<string>();bool disposed;int pending;
    public event Action<string>? Changed;
    public LibraryService(string directory)
    {
        connectionString=new SqliteConnectionStringBuilder{DataSource=System.IO.Path.Combine(directory,"library.db"),DefaultTimeout=5}.ToString();
        using var c=Open();using var cmd=c.CreateCommand();cmd.CommandText="""
        PRAGMA journal_mode=WAL;
        CREATE TABLE IF NOT EXISTS songs(path TEXT PRIMARY KEY COLLATE NOCASE,title TEXT NOT NULL,body TEXT NOT NULL,normtitle TEXT NOT NULL,stamp TEXT NOT NULL,warning TEXT NOT NULL,missing INTEGER NOT NULL DEFAULT 0,deleted INTEGER NOT NULL DEFAULT 0);
        CREATE TABLE IF NOT EXISTS preferred(path TEXT PRIMARY KEY COLLATE NOCASE);
        CREATE TABLE IF NOT EXISTS ignored(path TEXT PRIMARY KEY COLLATE NOCASE);
        CREATE TABLE IF NOT EXISTS memberships(category TEXT NOT NULL,path TEXT NOT NULL COLLATE NOCASE,PRIMARY KEY(category,path));
        CREATE VIRTUAL TABLE IF NOT EXISTS search USING fts5(path UNINDEXED,title,body);
        PRAGMA user_version=1;
        """;cmd.ExecuteNonQuery();
        debounce=new(_=>_ = ScanAsync(),null,Timeout.Infinite,Timeout.Infinite);
        reconcile=new(_=>_ = ScanAsync(),null,60000,60000);
    }
    SqliteConnection Open(){var c=new SqliteConnection(connectionString);c.Open();return c;}
    public void SetRoots(IEnumerable<string> paths)
    {
        lock(gate){roots=paths.Select(System.IO.Path.GetFullPath).Distinct(StringComparer.OrdinalIgnoreCase).ToArray();foreach(var w in watchers)w.Dispose();watchers.Clear();
        foreach(var path in roots){if(!Directory.Exists(path))continue;try{var w=new FileSystemWatcher(path){IncludeSubdirectories=true,NotifyFilter=NotifyFilters.FileName|NotifyFilters.DirectoryName|NotifyFilters.LastWrite|NotifyFilters.Size};w.Changed+=OnChange;w.Created+=OnChange;w.Deleted+=OnChange;w.Renamed+=OnChange;w.Error+=(s,e)=>Trigger();w.EnableRaisingEvents=true;watchers.Add(w);}catch(IOException){}}}
        Trigger();
    }
    void OnChange(object? sender,FileSystemEventArgs args)=>Trigger();
    void Trigger(){lock(gate){if(!disposed)debounce.Change(900,Timeout.Infinite);}}
    public static bool Supported(string path)=>new[]{".pptx",".ppt",".pdf"}.Contains(System.IO.Path.GetExtension(path).ToLowerInvariant())&&!System.IO.Path.GetFileName(path).StartsWith("~$");
    public async Task ScanAsync()
    {
        if(disposed||paused)return;if(!await scanner.WaitAsync(0)){Interlocked.Exchange(ref pending,1);return;}
        try{await Task.Run(()=>Scan());}catch(Exception e){if(!disposed)Changed?.Invoke("Ошибка индекса / Помилка індексу: "+e.Message);}finally{scanner.Release();if(Interlocked.Exchange(ref pending,0)==1)Trigger();}
    }
    void Scan(CancellationToken token=default)
    {
        string[] current;lock(gate)current=roots.ToArray();
        var known=new Dictionary<string,string>(StringComparer.OrdinalIgnoreCase);
        var absent=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        lock(gate){using var c=Open();using var cmd=c.CreateCommand();cmd.CommandText="SELECT path,stamp,missing FROM songs";using var reader=cmd.ExecuteReader();while(reader.Read()){var key=reader.GetString(0);known[key]=reader.GetString(1);if(reader.GetBoolean(2))absent.Add(key);}}
        int updated=0,found=0;var errors=new List<string>();
        foreach(var root in current)
        {
            if(disposed||paused)return;
            if(!Directory.Exists(root)){errors.Add("Папка недоступна / Папка недоступна: "+root);continue;}
            IEnumerable<string> files;
            try{files=Directory.EnumerateFiles(root,"*",new EnumerationOptions{RecurseSubdirectories=true,IgnoreInaccessible=true,AttributesToSkip=FileAttributes.ReparsePoint});}
            catch(Exception e) when(e is IOException or UnauthorizedAccessException){errors.Add(e.Message);continue;}
            try{foreach(string file in files){token.ThrowIfCancellationRequested();if(disposed||paused)return;if(!Supported(file))continue;found++;
                try{var info=new FileInfo(file);var stamp=info.Length+":"+info.LastWriteTimeUtc.Ticks;if(known.TryGetValue(file,out var old)&&old==stamp){if(absent.Contains(file))SetMissing(file,false);continue;}
                    var (text,warning)=ReadText(file);info.Refresh();if(stamp!=info.Length+":"+info.LastWriteTimeUtc.Ticks){Trigger();continue;}
                    Put(file,text,warning,stamp);known[file]=stamp;updated++;if(updated%100==0)Changed?.Invoke("Индексация / Індексація: "+found);
                }catch(Exception e) when(e is IOException or UnauthorizedAccessException or XmlException or InvalidDataException){Put(file,"","Не удалось прочитать / Не вдалося прочитати: "+e.Message,"");updated++;}
            }}catch(Exception e) when(e is IOException or UnauthorizedAccessException){errors.Add(e.Message);}
        }
        foreach(string path in known.Keys){if(disposed||paused)return;if(!absent.Contains(path)&&!File.Exists(path))SetMissing(path,true);}
        if(!disposed)Changed?.Invoke("Файлы / Файли: "+found+"; обновлено / оновлено: "+updated+(errors.Count>0?". "+string.Join("; ",errors):""));
    }
    void SetMissing(string path,bool missing){lock(gate){using var c=Open();using var cmd=c.CreateCommand();cmd.CommandText="UPDATE songs SET missing=$m WHERE path=$p AND missing<>$m";cmd.Parameters.AddWithValue("$m",missing?1:0);cmd.Parameters.AddWithValue("$p",path);cmd.ExecuteNonQuery();}}
    public void Put(string path,string body,string warning,string stamp)
    {
        lock(gate){using var c=Open();using var tx=c.BeginTransaction();using var cmd=c.CreateCommand();cmd.Transaction=tx;
        cmd.CommandText="SELECT count(*) FROM ignored WHERE path=$p";cmd.Parameters.AddWithValue("$p",path);if((long)cmd.ExecuteScalar()!>0)return;
        string title=System.IO.Path.GetFileNameWithoutExtension(path);
        cmd.CommandText="INSERT INTO songs(path,title,body,normtitle,stamp,warning) VALUES($p,$t,$b,$n,$s,$w) ON CONFLICT(path) DO UPDATE SET title=$t,body=$b,normtitle=$n,stamp=$s,warning=$w,missing=0";
        cmd.Parameters.AddWithValue("$t",title);cmd.Parameters.AddWithValue("$b",body);cmd.Parameters.AddWithValue("$n",Normalize(title));cmd.Parameters.AddWithValue("$s",stamp);cmd.Parameters.AddWithValue("$w",warning);cmd.ExecuteNonQuery();
        cmd.CommandText="DELETE FROM search WHERE path=$p";cmd.ExecuteNonQuery();cmd.CommandText="INSERT INTO search(path,title,body) VALUES($p,$n,$body)";cmd.Parameters.AddWithValue("$body",Normalize(body));cmd.ExecuteNonQuery();tx.Commit();}
    }
    static (string,string) ReadText(string path)
    {
        if(!path.EndsWith(".pptx",StringComparison.OrdinalIgnoreCase))return("","Поиск по названию. Извлечение текста PPT/PDF подключается с импортом форматов. / Пошук за назвою; імпорт формату ще не підключено.");
        using var zip=ZipFile.OpenRead(path);var result=new StringBuilder();XNamespace a="http://schemas.openxmlformats.org/drawingml/2006/main";
        var slides=zip.Entries.Where(e=>Regex.IsMatch(e.FullName,@"^ppt/slides/slide\d+\.xml$")).OrderBy(e=>int.Parse(Regex.Match(e.FullName,@"\d+").Value)).ToList();
        if(slides.Count==0)throw new InvalidDataException("Слайды не найдены / Слайди не знайдено");
        foreach(var entry in slides)
        {
            if(entry.Length>16*1024*1024)throw new InvalidDataException("Слишком большой XML слайда / Завеликий XML слайда");
            using var stream=entry.Open();using var reader=XmlReader.Create(stream,new XmlReaderSettings{DtdProcessing=DtdProcessing.Prohibit,XmlResolver=null,MaxCharactersInDocument=16*1024*1024});
            var doc=XDocument.Load(reader,LoadOptions.PreserveWhitespace);
            foreach(var p in doc.Descendants(a+"p")){foreach(var n in p.Descendants().Where(n=>n.Name==a+"t"||n.Name==a+"br"))result.Append(n.Name==a+"br"?"\n":n.Value);result.AppendLine();}
            if(result.Length>2_000_000)throw new InvalidDataException("Слишком большой текст / Завеликий текст");
        }
        return(result.ToString(),result.Length==0?"Текстовый слой не найден / Текстовий шар не знайдено":"");
    }
    public static string Normalize(string value)
    {
        const string latin="aceiopxykmtbh";const string cyrillic="асеіорхукмтвн";
        var sb=new StringBuilder();foreach(char raw in value.ToLowerInvariant().Normalize(NormalizationForm.FormKC)){char ch=raw=='ё'?'е':raw;int index=latin.IndexOf(ch);if(index>=0&&index<cyrillic.Length)ch=cyrillic[index];sb.Append(char.IsLetterOrDigit(ch)?ch:' ');}return Regex.Replace(sb.ToString(),@"\s+"," ").Trim();
    }
    public List<Song> List(Guid? category=null,bool deleted=false)
    {
        lock(gate){using var c=Open();using var cmd=c.CreateCommand();cmd.CommandText="SELECT path,title,'',warning,missing,deleted,EXISTS(SELECT 1 FROM preferred p WHERE p.path=songs.path) FROM songs WHERE deleted=$d"+(category!=null?" AND path IN(SELECT path FROM memberships WHERE category=$cat)":"")+" ORDER BY title COLLATE NOCASE,path";cmd.Parameters.AddWithValue("$d",deleted?1:0);if(category!=null)cmd.Parameters.AddWithValue("$cat",category.ToString());using var r=cmd.ExecuteReader();var rows=new List<Song>();while(r.Read()){var song=ReadSong(r) with{Preferred=r.GetBoolean(6)};if(deleted||roots.Any(root=>Within(song.Path,root)))rows.Add(song);}return rows;}
    }
    static bool Within(string file,string root)=>file.StartsWith(root.TrimEnd('\\','/')+System.IO.Path.DirectorySeparatorChar,StringComparison.OrdinalIgnoreCase);
    static Song ReadSong(SqliteDataReader r)=>new(r.GetString(0),r.GetString(1),r.GetString(2),r.GetString(3),r.GetInt64(4)!=0,r.GetInt64(5)!=0);
    public Song? Get(string path,bool includeText=true){lock(gate){using var c=Open();using var cmd=c.CreateCommand();cmd.CommandText="SELECT path,title,"+(includeText?"body":"''")+",warning,missing,deleted FROM songs WHERE path=$p";cmd.Parameters.AddWithValue("$p",path);using var r=cmd.ExecuteReader();return r.Read()?ReadSong(r):null;}}
    public List<Song> Search(string query,CancellationToken token=default)
    {
        string norm=Normalize(query);if(norm.Length==0)return List();if(norm.Length>200)norm=norm[..200];
        var names=List();var bodyMatches=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        lock(gate){using var c=Open();using var cmd=c.CreateCommand();cmd.CommandText="SELECT path FROM search WHERE search MATCH $q LIMIT 5000";
        string[] words=norm.Split(' ',StringSplitOptions.RemoveEmptyEntries);cmd.Parameters.AddWithValue("$q",query.Contains('"')?"\""+norm+"\"":string.Join(" AND ",words.Select(w=>"\""+w+"\"*")));using var r=cmd.ExecuteReader();while(r.Read())bodyMatches.Add(r.GetString(0));}
        var matches=new List<Song>();foreach(var song in names){token.ThrowIfCancellationRequested();string title=Normalize(song.Title);double rank=title==norm?100:title.Contains(norm)?90:bodyMatches.Contains(song.Path)?75:0;
            if(rank==0){int distance=Distance(title,norm);if(distance<=Math.Max(1,norm.Length/4))rank=60-distance;else foreach(var word in title.Split(' '))if(norm.Length>=4&&Distance(word,norm)<=Math.Max(1,norm.Length/5)){rank=45;break;}}
            if(rank>0)matches.Add(song with{Score=rank});}
        return matches.OrderByDescending(s=>s.Score).ThenByDescending(s=>s.Preferred).ThenBy(s=>s.Title).ThenBy(s=>s.Path).ToList();
    }
    static int Distance(string a,string b){if(a.Length>200||b.Length>200)return 999;var d=new int[a.Length+1,b.Length+1];for(int i=0;i<=a.Length;i++)d[i,0]=i;for(int j=0;j<=b.Length;j++)d[0,j]=j;for(int i=1;i<=a.Length;i++)for(int j=1;j<=b.Length;j++){d[i,j]=Math.Min(Math.Min(d[i-1,j]+1,d[i,j-1]+1),d[i-1,j-1]+(a[i-1]==b[j-1]?0:1));if(i>1&&j>1&&a[i-1]==b[j-2]&&a[i-2]==b[j-1])d[i,j]=Math.Min(d[i,j],d[i-2,j-2]+1);}return d[a.Length,b.Length];}
    public void Membership(string path,Guid category,bool add){lock(gate){using var c=Open();using var cmd=c.CreateCommand();cmd.CommandText=add?"INSERT OR IGNORE INTO memberships(category,path) VALUES($c,$p)":"DELETE FROM memberships WHERE category=$c AND path=$p";cmd.Parameters.AddWithValue("$c",category.ToString());cmd.Parameters.AddWithValue("$p",path);cmd.ExecuteNonQuery();}}
    public void Delete(string path,bool permanent=false,bool restore=false){lock(gate){using var c=Open();using var tx=c.BeginTransaction();using var cmd=c.CreateCommand();cmd.Transaction=tx;cmd.Parameters.AddWithValue("$p",path);
        if(!restore){cmd.CommandText="DELETE FROM preferred WHERE path=$p";cmd.ExecuteNonQuery();}
        if(permanent){cmd.CommandText="INSERT OR IGNORE INTO ignored(path) VALUES($p);DELETE FROM songs WHERE path=$p;DELETE FROM search WHERE path=$p;DELETE FROM memberships WHERE path=$p";}else{cmd.CommandText="UPDATE songs SET deleted=$d WHERE path=$p";cmd.Parameters.AddWithValue("$d",restore?0:1);}cmd.ExecuteNonQuery();tx.Commit();}}
    public void Dispose(){lock(gate){disposed=true;debounce.Dispose();reconcile.Dispose();foreach(var w in watchers)w.Dispose();watchers.Clear();}}
}
