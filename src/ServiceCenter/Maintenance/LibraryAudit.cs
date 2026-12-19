// SPDX-License-Identifier: GPL-3.0-only
using System.Diagnostics;
using System.IO;
using System.Security.Cryptography;
using System.Text.Json;
using Microsoft.Data.Sqlite;
using ServiceCenter.Comparison;
using ServiceCenter.Telegram.Unigram;

namespace ServiceCenter.Maintenance;

[Flags]
internal enum Finding
{
    None=0, Exact=1, Aliases=2, SameText=4, DifferentLayout=8, Versions=16,
    Damaged=32, EmptySlides=64, Fonts=128, LostTrack=256, Missing=512, Unavailable=1024
}
internal sealed record BindingInfo(string Path,string Track,Guid? Queue,string Name)
{
    internal static BindingInfo[] Snapshot(AppState state)=>state.SongTracks.Select(k=>new BindingInfo(k.Key,k.Value,null,""))
        .Concat(state.SavedQueues.SelectMany(q=>q.Tracks.Select(k=>new BindingInfo(k.Key,k.Value,q.Id,q.Name)))).ToArray();
}
internal sealed class Inspection(string path,bool registered=true)
{
    internal readonly string Path=path;
    internal readonly bool Registered=registered;
    internal string Name=>System.IO.Path.GetFileName(Path);
    internal string Hash="",Error="";
    internal DeckFacts? Deck;
    internal int LyricsId=-1;
    internal Finding Flags;
    internal string[] AbsentFonts=[];
    internal List<BindingInfo> Lost=[];
    internal bool Preferred;
    internal long Bytes;
    internal DateTime Modified;
    public override string ToString()=>(Preferred?"★   ":"")+Name+"    ·    "+System.IO.Path.GetFileName(System.IO.Path.GetDirectoryName(Path));
}
internal sealed record AuditGroup(Inspection[] Files,Finding Flags)
{
    // The full group can contain both duplicate copies and an edited verse. A narrower
    // filter must identify only the files that actually meet that criterion.
    internal IEnumerable<AuditGroup> Filter(Finding criterion)
    {
        if(criterion==Finding.None){yield return this;yield break;}
        if((Flags&criterion)==0)yield break;
        if(criterion==Finding.Versions){yield return new(Files,criterion);yield break;}
        if(criterion==Finding.Exact)
        {
            foreach(var set in Files.Where(f=>f.Hash!="").GroupBy(f=>f.Hash))
                if(set.Count()>1)yield return new(set.ToArray(),criterion);
            yield break;
        }
        if(criterion is Finding.SameText or Finding.Aliases or Finding.DifferentLayout)
        {
            foreach(var set in Files.Where(f=>f.LyricsId>=0).GroupBy(f=>f.LyricsId))
                if(set.Count()>1&&set.Any(f=>(f.Flags&criterion)!=0))yield return new(set.ToArray(),criterion);
            yield break;
        }
        foreach(var file in Files.Where(f=>(f.Flags&criterion)!=0))yield return new([file],criterion);
    }
}
internal sealed record AuditStatus(int Done,int Count,string Name);
internal sealed class LibraryAudit
{
    internal List<Inspection> Files {get;}=[];
    internal int Cached {get;private set;}
    internal List<AuditGroup> Groups {get;private set;}=[];
    internal int Total=>Files.Count(f=>f.Registered);
    internal void Group(CancellationToken token)=>Groups=AuditGrouping.Build(Files,token);

    // Address cache entries by actual file contents. Font availability and accompaniment paths
    // are always checked against the current PC, even on a cache hit.
    internal static async Task<LibraryAudit> Run(Song[] songs,BindingInfo[] tracks,string data,ISet<string> installed,
        IProgress<AuditStatus>? progress,CancellationToken token)
    {
        var result=new LibraryAudit();
        token.ThrowIfCancellationRequested();
        var indexed=new Dictionary<string,Inspection>(StringComparer.OrdinalIgnoreCase);
        foreach(var s in songs)
        {
            if(!SongComparison.Supported(s.Path)||s.Deleted)continue;
            indexed.TryAdd(s.Path,new(s.Path){Preferred=s.Preferred});
        }
        var files=indexed.Values.ToArray();
        string location=Path.Combine(data,"library-review");
        Directory.CreateDirectory(location);
        using var cache=new SqliteConnection(new SqliteConnectionStringBuilder{DataSource=Path.Combine(location,"review.db"),Pooling=false}.ToString());
        cache.Open();
        using var cmd=cache.CreateCommand();
        cmd.CommandText="CREATE TABLE IF NOT EXISTS facts1(hash TEXT PRIMARY KEY,body TEXT NOT NULL)";
        cmd.ExecuteNonQuery();
        var key=cmd.Parameters.Add("$hash",SqliteType.Text);var body=cmd.Parameters.Add("$body",SqliteType.Text);
        var memo=new Dictionary<string,DeckFacts>();
        var elapsed=Stopwatch.StartNew();
        using var tx=cache.BeginTransaction();cmd.Transaction=tx;
        for(int i=0;i<files.Length;i++)
        {
            token.ThrowIfCancellationRequested();
            var row=files[i];
            if(i==0||elapsed.ElapsedMilliseconds>=120||row.Path.EndsWith(".ppt",StringComparison.OrdinalIgnoreCase))
            {
                progress?.Report(new(i,files.Length,row.Name));elapsed.Restart();
            }
            try
            {
                using var guard=new FileStream(row.Path,FileMode.Open,FileAccess.Read,FileShare.Read,65536,true);
                row.Bytes=guard.Length;row.Modified=File.GetLastWriteTime(row.Path);
                row.Hash=Convert.ToHexString(await SHA256.HashDataAsync(guard,token).ConfigureAwait(false));
                string id=Path.GetExtension(row.Path).ToLowerInvariant()+row.Hash;
                if(!memo.TryGetValue(id,out var facts))
                {
                    cmd.CommandText="SELECT body FROM facts1 WHERE hash=$hash";key.Value=id;body.Value="";
                    if(cmd.ExecuteScalar() is string json)
                    {
                        try{facts=JsonSerializer.Deserialize<DeckFacts>(json);}catch(JsonException){}
                    }
                }
                if(facts!=null)result.Cached++;
                else
                {
                    string? conversion=null;
                    try
                    {
                        var path=row.Path;
                        if(path.EndsWith(".ppt",StringComparison.OrdinalIgnoreCase))
                        {
                            // Keep the office profile path short, and let the converter open only our private copy.
                            conversion=Directory.CreateTempSubdirectory("sc-review-").FullName;
                            string source=Path.Combine(conversion,"song.ppt");
                            guard.Position=0;
                            await using(var copy=new FileStream(source,FileMode.CreateNew,FileAccess.Write,FileShare.None,65536,true))
                                await guard.CopyToAsync(copy,token).ConfigureAwait(false);
                            path=await ImportService.ConvertPptAsync(source,conversion,token).ConfigureAwait(false);
                        }
                        facts=DeckInspector.Read(path,token);
                    }
                    finally
                    {
                        if(conversion!=null&&Directory.Exists(conversion))
                            try{Directory.Delete(conversion,true);}catch(Exception e)when(e is IOException or UnauthorizedAccessException){}
                    }
                    cmd.CommandText="INSERT OR REPLACE INTO facts1(hash,body) VALUES($hash,$body)";
                    key.Value=id;body.Value=JsonSerializer.Serialize(facts);cmd.ExecuteNonQuery();
                }
                memo[id]=facts;row.Deck=facts;
                if(facts.Empty.Length!=0)row.Flags|=Finding.EmptySlides;
                row.AbsentFonts=facts.Fonts.Where(f=>!installed.Contains(f)).ToArray();
                if(row.AbsentFonts.Length!=0)row.Flags|=Finding.Fonts;
            }
            catch(OperationCanceledException){throw;}
            catch(Exception e)when(e is not (SqliteException or OutOfMemoryException))
            {
                row.Flags|=e is FileNotFoundException or DirectoryNotFoundException?Finding.Missing:
                    row.Hash==""||e is UnauthorizedAccessException or InvalidOperationException?Finding.Unavailable:Finding.Damaged;
                row.Error=e.Message;
            }
        }
        tx.Commit();
        foreach(var binding in tracks)
        {
            token.ThrowIfCancellationRequested();
            if(SelectedVideo.ParseLink(binding.Track)!=null||File.Exists(binding.Track))continue;
            if(!indexed.TryGetValue(binding.Path,out var item))indexed[binding.Path]=item=new Inspection(binding.Path,false);
            item.Lost.Add(binding);item.Flags|=Finding.LostTrack;
        }
        result.Files.AddRange(indexed.Values);
        progress?.Report(new(files.Length,files.Length,""));
        result.Group(token);
        return result;
    }
}
