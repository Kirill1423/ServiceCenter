// SPDX-License-Identifier: GPL-3.0-only
using System.IO;

namespace ServiceCenter;

// Only our two generated files under content-addressed directories are eligible for removal.
internal sealed class CacheStorage(string directory)
{
    readonly string root=Path.GetFullPath(directory);
    readonly Dictionary<string,(long Bytes,DateTime Last)> entries=new(StringComparer.OrdinalIgnoreCase);
    static readonly Dictionary<string,int> pins=new(StringComparer.OrdinalIgnoreCase);
    const string Pdf="slides.pdf";
    static bool Key(string name)=>name.Length==64&&name.All(char.IsAsciiHexDigit);
    public long Bytes {get;private set;}
    public int Count=>entries.Count;
    public bool Contains(string key)=>entries.ContainsKey(key);
    public string DirectoryPath=>root;
    sealed class Lease(string folder):IDisposable
    {
        public void Dispose(){lock(pins)if(--pins[folder]==0)pins.Remove(folder);}
    }
    public static IDisposable Pin(string folder)
    {
        lock(pins)
        {
            if(Directory.Exists(folder)&&File.GetAttributes(folder).HasFlag(FileAttributes.ReparsePoint))
                throw new IOException("Cache link");
            pins[folder]=pins.GetValueOrDefault(folder)+1;
            return new Lease(folder);
        }
    }
    public void Scan(CancellationToken token)
    {
        entries.Clear();Bytes=0;
        if(!Directory.Exists(root))return;
        foreach(var folder in Directory.EnumerateDirectories(root))
        {
            token.ThrowIfCancellationRequested();
            string name=Path.GetFileName(folder);
            if(Key(name))Observe(name);
        }
    }
    public void Observe(string key)
    {
        if(!Key(key))throw new ArgumentException(nameof(key));
        if(entries.Remove(key,out var last))Bytes-=last.Bytes;
        var folder=new DirectoryInfo(Path.Combine(root,key));
        if(!folder.Exists||folder.Attributes.HasFlag(FileAttributes.ReparsePoint))return;
        var pdf=new FileInfo(Path.Combine(folder.FullName,Pdf));
        var frames=new FileInfo(Path.Combine(folder.FullName,SlideArchive.FileName));
        long size=(pdf.Exists?pdf.Length:0)+(frames.Exists?frames.Length:0);
        entries[key]=(size,folder.LastWriteTimeUtc);
        Bytes+=size;
    }

    public List<string> Trim(long limit,string? active,bool clear=false,bool age=false,ISet<string>? priority=null)
    {
        var removed=new List<string>();
        if(!age&&!clear&&Bytes<=limit)return removed;
        var stale=DateTime.UtcNow.AddDays(-30);
        foreach(var pair in entries.OrderBy(p=>priority?.Contains(p.Key)==true).ThenBy(p=>p.Value.Last).ToArray())
        {
            if(pair.Key==active||!clear&&Bytes<=limit&&(!age||pair.Value.Last>=stale))continue;
            var folder=Path.Combine(root,pair.Key);
            try
            {
                lock(pins)
                {
                    if(pins.ContainsKey(folder))continue;
                    if(Directory.Exists(folder))
                    {
                        if(File.GetAttributes(root).HasFlag(FileAttributes.ReparsePoint)||File.GetAttributes(folder).HasFlag(FileAttributes.ReparsePoint))continue;
                        File.Delete(Path.Combine(folder,SlideArchive.FileName));
                        File.Delete(Path.Combine(folder,Pdf));
                        if(!Directory.EnumerateFileSystemEntries(folder).Any())Directory.Delete(folder);
                    }
                }
                Bytes-=pair.Value.Bytes;
                entries.Remove(pair.Key);removed.Add(pair.Key);
            }
            catch(Exception ex)when(ex is IOException or UnauthorizedAccessException){Observe(pair.Key);}
        }
        return removed;
    }
}
