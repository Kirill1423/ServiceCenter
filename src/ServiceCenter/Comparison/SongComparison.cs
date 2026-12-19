// SPDX-License-Identifier: GPL-3.0-only
using System.IO;
using System.Text.RegularExpressions;
using ServiceCenter.Telegram;

namespace ServiceCenter.Comparison;

public sealed record SharedSong(string Name,string[] Slides,string Issue="")
{
    public Guid SelectionId {get;init;}
    public void Validate()
    {
        if(string.IsNullOrWhiteSpace(Name)||Name.Length>255||Name.IndexOfAny(Path.GetInvalidFileNameChars())>=0||
           Issue is not ("" or "missing" or "format" or "noText" or "error" or "limit")||
           Slides==null||Slides.Length>2000||Slides.Any(s=>s==null||s.Length>65536)||
           (Issue==""&&(Slides.Length==0||!Slides.Any(s=>!string.IsNullOrWhiteSpace(s))))||
           (Issue!=""&&Slides.Length!=0))throw new InvalidDataException("Некорректные данные песни.");
    }
    public bool Same(SharedSong other)=>Name==other.Name&&Issue==other.Issue&&Slides.SequenceEqual(other.Slides);
}
public sealed record LocalSong(string Path,string Digest,SharedSong Song);
public sealed record SongPair(SharedSong Primary,LocalSong Secondary,IReadOnlyList<SlideChange> Changes)
{
    internal LyricAlignment? Alignment {get;init;}
    public bool Editable=>Path.GetExtension(Secondary.Path).Equals(".pptx",StringComparison.OrdinalIgnoreCase);
    public static SongPair Compare(SharedSong primary,LocalSong secondary,CancellationToken token=default)
    {
        primary.Validate();secondary.Song.Validate();
        if(primary.Issue!=""||secondary.Song.Issue!="")throw new InvalidDataException("Текст слайдов недоступен.");
        var alignment=new LyricAlignment(primary.Slides,secondary.Song.Slides,token);
        return new(primary,secondary,alignment.Changes){Alignment=alignment};
    }
}
public static class SongComparison
{
    public const int MaxSongs=500;
    public static bool Supported(string path)=>Path.GetExtension(path).ToLowerInvariant() is ".pptx" or ".ppt";
    public static async Task<LocalSong> Read(string path,string cache,CancellationToken token=default)
    {
        token.ThrowIfCancellationRequested();
        string name=Path.GetFileName(path);
        LocalSong Error(string message)=>new(path,"",new(name,[],message));
        if(!Supported(path))return Error("format");
        if(!File.Exists(path))return Error("missing");
        string? conversionFolder=null;
        try
        {
            using var guard=new FileStream(path,FileMode.Open,FileAccess.Read,FileShare.Read);
            var digest=Convert.ToHexString(await System.Security.Cryptography.SHA256.HashDataAsync(guard,token).ConfigureAwait(false));
            var input=path;
            if(path.EndsWith(".ppt",StringComparison.OrdinalIgnoreCase))
            {
                conversionFolder=Path.Combine(Path.GetFullPath(cache),Guid.NewGuid().ToString("N"));
                input=await ImportService.ConvertPptAsync(path,conversionFolder,token).ConfigureAwait(false);
            }
            var slides=PresentationComparison.ReadSlides(input,token);
            if(!slides.Any(t=>t.Length>0))return Error("noText");
            if(slides.Any(t=>t.Length>65536)||slides.Sum(s=>(long)s.Length)>1_000_000)return Error("limit");
            return new(path,digest,new(name,slides));
        }
        catch(OperationCanceledException){throw;}
        catch(Exception){return Error("error");}
        finally
        {
            if(conversionFolder!=null&&Directory.Exists(conversionFolder))
            {
                try{Directory.Delete(conversionFolder,true);}
                catch(Exception e)when(e is IOException or UnauthorizedAccessException){}
            }
        }
    }
    public static async Task<SharedSong[]> Snapshot(string[] paths,string cache,CancellationToken token)
    {
        if(paths.Length is 0 or >MaxSongs)throw new InvalidDataException("Выберите от 1 до 500 песен.");
        var list=new List<SharedSong>();long size=0;
        foreach(string path in paths)
        {
            var song=(await Read(path,cache,token).ConfigureAwait(false)).Song;
            song.Validate();
            if((size+=song.Slides.Sum(s=>(long)s.Length))>4_000_000)throw new InvalidDataException("Слишком много текста. Выберите меньше песен.");
            list.Add(song);
        }
        return list.ToArray();
    }
    public static string Normalize(string value)=>Regex.Replace(value.Normalize(),@"\s+"," ").Trim();
}

// Group once for a whole queue instead of walking thousands of library records for every song.
public sealed class SongCatalog
{
    readonly Dictionary<string,string?> queued,stored;
    public SongCatalog(IEnumerable<string> queue,IEnumerable<Song> library)
    {
        static Dictionary<string,string?> Index(IEnumerable<string> paths)=>paths.Where(SongComparison.Supported)
            .Distinct(StringComparer.OrdinalIgnoreCase).GroupBy(PresentationFiles.Key)
            .ToDictionary(group=>group.Key,group=>group.Count()==1?group.First():null);
        queued=Index(queue);
        stored=Index(library.Where(s=>!s.Deleted&&!s.Missing).Select(s=>s.Path));
    }
    public string? Match(SharedSong primary)
    {
        string key=PresentationFiles.Key(primary.Name);
        if(key.Length==0)return null;
        return queued.TryGetValue(key,out var path)?path:stored.GetValueOrDefault(key);
    }
}
