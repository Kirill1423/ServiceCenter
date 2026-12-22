// SPDX-License-Identifier: GPL-3.0-only
using System.Diagnostics;
using System.IO;
using System.Security.Cryptography;
using System.Text;

namespace ServiceCenter;

public static partial class PresentationLoader
{
    static readonly SemaphoreSlim officeGate=new(1,1);
    static readonly SemaphoreSlim pagesGate=new(1,1);
    static Process? officeProcess;
    static FileStream? profileLock;
    static readonly Dictionary<string,string[]> legacyCues=new();
    static int legacyCharacters;
    static PresentationLoader(){AppDomain.CurrentDomain.ProcessExit+=(_,_)=>CleanProfile();}

    static void KillOffice()
    {
        var process=Interlocked.Exchange(ref officeProcess,null);
        if(process==null)return;
        try{if(!process.HasExited){process.Kill(true);process.WaitForExit(5000);}}
        catch(InvalidOperationException){}catch(System.ComponentModel.Win32Exception){}
        finally{process.Dispose();}
    }
    public static void CleanProfile()
    {
        KillOffice();
        if(!officeGate.Wait(0))return;
        try{profileLock?.Dispose();profileLock=null;}
        finally{officeGate.Release();}
    }
    static string AcquireProfile(string converter)
    {
        // A fresh Impress profile scans all extensions. Reuse only this application's
        // initialized profile, with a separate slot for simultaneous instances.
        if(profileLock!=null)return Path.GetDirectoryName(profileLock.Name)!;
        var version=File.GetLastWriteTimeUtc(converter).Ticks.ToString();
        var root=Path.Combine(Path.GetTempPath(),"ServiceCenter-Impress",version);
        for(int slot=0;slot<16;slot++)
        {
            var folder=Path.Combine(root,slot.ToString());
            Directory.CreateDirectory(folder);
            try
            {
                profileLock=new FileStream(Path.Combine(folder,"host.lock"),FileMode.OpenOrCreate,FileAccess.ReadWrite,FileShare.None);
                return folder;
            }
            catch(IOException)when(slot<15){}
        }
        throw new IOException("Impress profile unavailable");
    }
    static void StartOffice(string converter)
    {
        if(officeProcess is {HasExited:false})return;
        KillOffice();
        var profile=AcquireProfile(converter);
        var info=new ProcessStartInfo(converter){UseShellExecute=false,CreateNoWindow=true};
        foreach(var arg in new[]{"-env:UserInstallation="+new Uri(profile).AbsoluteUri,"--headless","--norestore","--nodefault","--nofirststartwizard","--accept=pipe,name="+officePipe+";urp;StarOffice.ServiceManager"})
            info.ArgumentList.Add(arg);
        officeProcess=Process.Start(info)??throw new IOException("Не удалось запустить компонент показа.");
        OfficeJob.Attach(officeProcess);
    }
    public static async Task WarmAsync(string converter,CancellationToken token)
    {
        await officeGate.WaitAsync(token).ConfigureAwait(false);
        try{StartOffice(converter);}finally{officeGate.Release();}
    }

    internal static string CacheKey(string digest,string? converter)
    {
        string version=converter==null?"pdf-v2":
            "office-v2|"+File.GetLastWriteTimeUtc(converter).Ticks+"|"+
            Directory.GetLastWriteTimeUtc(Environment.GetFolderPath(Environment.SpecialFolder.Fonts)).Ticks+"|"+
            Directory.GetLastWriteTimeUtc(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"Microsoft","Windows","Fonts")).Ticks;
        return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(digest+version)));
    }

    static void RememberNotes(string digest,string[] values)
    {
        if(values.Length==0)return;
        lock(legacyCues)
        {
            if(legacyCues.ContainsKey(digest))return;
            var size=values.Sum(s=>s.Length);
            while(legacyCues.Count>=128||legacyCharacters+size>4_000_000&&legacyCues.Count!=0)
            {
                var first=legacyCues.First();
                legacyCharacters-=first.Value.Sum(s=>s.Length);
                legacyCues.Remove(first.Key);
            }
            legacyCues.Add(digest,values);legacyCharacters+=size;
        }
    }
    static async Task<SpeakerNotes?> ReadNotes(string path,string digest,CancellationToken token)
    {
        try
        {
            if(path.EndsWith(".pptx",StringComparison.OrdinalIgnoreCase))
                return new(path,digest,PowerPointNotes.ReadAll(path,token));
            if(!path.EndsWith(".ppt",StringComparison.OrdinalIgnoreCase))return null;
            string[]? notes;
            lock(legacyCues)legacyCues.TryGetValue(digest,out notes);
            if(notes==null)
            {
                using var snapshot=await Snapshot.Create(path,digest,token);
                notes=await LegacyNotesAsync(snapshot.Name,token);
                RememberNotes(digest,notes);
            }
            return new(path,digest,(string[])notes.Clone());
        }
        catch(OperationCanceledException){throw;}
        catch(Exception){return null;} // Notes failures must never block the public slides.
    }

    public static async Task<PresenterDocument> OpenAsync(string path,string cache,CancellationToken cancellation=default)
    {
        cancellation.ThrowIfCancellationRequested();
        bool pdf=path.EndsWith(".pdf",StringComparison.OrdinalIgnoreCase);
        try
        {
            var result=await Task.Run(()=>PrepareCore(path,cache,true,cancellation),cancellation);
            try
            {
                cancellation.ThrowIfCancellationRequested();
                var document=new PresenterDocument{SourcePath=path,OfficeRendered=!pdf,CacheKey=result.Key};
                result.Archive.Attach(document);
                if(result.Notes?.Count==document.Slides.Count)document.Notes=result.Notes;
                return document;
            }
            catch{result.Archive.Dispose();throw;}
        }
        catch(Exception error)when(!cancellation.IsCancellationRequested&&path.EndsWith(".pptx",StringComparison.OrdinalIgnoreCase)
            &&error is IOException or InvalidDataException or System.ComponentModel.Win32Exception or System.Runtime.InteropServices.COMException)
        {
            var basic=PresenterDocument.Load(path);
            basic.RenderWarning="Точный показ недоступен. Проверьте оформление. / Точний показ недоступний. Перевірте оформлення. "+error.Message;
            try{basic.Notes=await SpeakerNotes.OpenAsync(path,cancellation);}catch(Exception ex)when(ex is not OperationCanceledException){}
            return basic;
        }
    }

    internal static async Task<string> PrepareAsync(string path,string cache,CancellationToken token)
    {
        var result=await PrepareCore(path,cache,false,token);
        result.Archive.Dispose();
        return result.Key;
    }

    static async Task<(string Key,SlideArchive Archive,SpeakerNotes? Notes)> PrepareCore(string path,string cache,bool opening,CancellationToken token)
    {
        var digest=await DigestAsync(path,token);
        bool pdf=path.EndsWith(".pdf",StringComparison.OrdinalIgnoreCase);
        var converter=pdf?null:ImportService.ConverterPath()??throw new IOException("LibreOffice unavailable");
        string key=CacheKey(digest,converter),folder=Path.GetFullPath(Path.Combine(cache,key));
        using var pin=CacheStorage.Pin(folder);
        var archive=TryOpen(folder,token);
        if(archive==null)
        {
            Directory.CreateDirectory(folder);
            using var pdfCopy=pdf?await Snapshot.Create(path,digest,token):null;
            string input=pdfCopy?.Name??await ConvertSlides(path,folder,converter!,digest,token);
            await pagesGate.WaitAsync(token);
            try
            {
                archive=TryOpen(folder,token);
                if(archive==null)
                {
                    try{await SlideArchive.CreateAsync(input,folder,token);}
                    catch(Exception)when(!pdf&&!token.IsCancellationRequested)
                    {
                        // A damaged intermediate PDF can be regenerated from its source.
                        File.Delete(input);
                        await ConvertSlides(path,folder,converter!,digest,token);
                        await SlideArchive.CreateAsync(input,folder,token);
                    }
                    archive=new SlideArchive(folder);
                }
            }
            finally{pagesGate.Release();}
        }
        try
        {
            if(opening)
            {
                try{Directory.SetLastWriteTimeUtc(folder,DateTime.UtcNow);}catch(IOException){}catch(UnauthorizedAccessException){}
            }
            var notes=opening||path.EndsWith(".ppt",StringComparison.OrdinalIgnoreCase)?await ReadNotes(path,digest,token):null;
            token.ThrowIfCancellationRequested();
            return (key,archive,notes);
        }
        catch{archive.Dispose();throw;}
    }
    static SlideArchive? TryOpen(string folder,CancellationToken token)
    {
        if(!File.Exists(Path.Combine(folder,SlideArchive.FileName)))return null;
        SlideArchive? archive=null;
        try{archive=new SlideArchive(folder);archive.Verify(token);return archive;}
        catch(Exception error)when(error is IOException or InvalidDataException){archive?.Dispose();return null;}
        catch{archive?.Dispose();throw;}
    }
    internal static async Task<string> DigestAsync(string path,CancellationToken token)
    {
        using var input=new FileStream(path,FileMode.Open,FileAccess.Read,FileShare.ReadWrite|FileShare.Delete);
        return Convert.ToHexString(await SHA256.HashDataAsync(input,token).ConfigureAwait(false));
    }

    // Never keep an operator's file open while waiting for Impress or rendering pages.
    // A change between the initial hash and the copy must not pollute another revision's cache.
    sealed class Snapshot(string name):IDisposable
    {
        public string Name=>name;
        public static async Task<Snapshot> Create(string path,string digest,CancellationToken token)
        {
            var copy=new Snapshot(Path.Combine(Path.GetTempPath(),"ServiceCenter-"+Guid.NewGuid().ToString("N")+Path.GetExtension(path)));
            try
            {
                using var hash=IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
                using var input=new FileStream(path,FileMode.Open,FileAccess.Read,FileShare.ReadWrite|FileShare.Delete);
                using var output=new FileStream(copy.Name,FileMode.CreateNew,FileAccess.Write,FileShare.None);
                byte[] buffer=new byte[65536];
                int count;
                while((count=await input.ReadAsync(buffer,token).ConfigureAwait(false))!=0)
                {
                    hash.AppendData(buffer,0,count);
                    await output.WriteAsync(buffer.AsMemory(0,count),token).ConfigureAwait(false);
                }
                if(Convert.ToHexString(hash.GetHashAndReset())!=digest)
                    throw new IOException("Файл изменён при чтении. / Файл змінено під час читання.");
                return copy;
            }
            catch{copy.Dispose();throw;}
        }
        public void Dispose()
        {
            try{File.Delete(name);}catch(IOException){}catch(UnauthorizedAccessException){}
        }
    }

    public static async Task<string> RenderPdfAsync(string path,string cache,string converter,CancellationToken cancellation=default)
    {
        var digest=await DigestAsync(path,cancellation).ConfigureAwait(false);
        string folder=Path.GetFullPath(Path.Combine(cache,CacheKey(digest,converter)));
        using var pin=CacheStorage.Pin(folder);
        Directory.CreateDirectory(folder);
        return await ConvertSlides(path,folder,converter,digest,cancellation).ConfigureAwait(false);
    }

    // A private Impress process may stop during startup or while exporting a snapshot.
    // Retry only the read-only export. File edits, cache commits and cancellations never replay.
    internal static async Task<string[]> ExportWithRecovery(Func<Task<string[]>> export,Action restart,CancellationToken token)
    {
        long start=Environment.TickCount64;
        try{return await export().ConfigureAwait(false);}
        catch(IOException)when(!token.IsCancellationRequested&&Environment.TickCount64-start<20000)
        {
            token.ThrowIfCancellationRequested();
            restart();
            token.ThrowIfCancellationRequested();
            return await export().ConfigureAwait(false);
        }
    }

    static async Task<string> ConvertSlides(string path,string folder,string converter,string digest,CancellationToken token)
    {
        string pdf=Path.Combine(folder,"slides.pdf");
        if(File.Exists(pdf)&&new FileInfo(pdf).Length>0)return pdf;
        await officeGate.WaitAsync(token).ConfigureAwait(false);
        try
        {
            if(File.Exists(pdf)&&new FileInfo(pdf).Length>0)return pdf;
            StartOffice(converter);
            var pending=Path.Combine(folder,Guid.NewGuid().ToString("N")+".tmp.pdf");
            try
            {
                using var snapshot=await Snapshot.Create(path,digest,token).ConfigureAwait(false);
                async Task<string[]> Export()
                {
                    var cues=await RunOfficeAsync(converter,snapshot.Name,token,-1,"",pending).ConfigureAwait(false);
                    token.ThrowIfCancellationRequested();
                    if(!File.Exists(pending)||new FileInfo(pending).Length==0)throw new IOException("Не удалось подготовить слайды.");
                    return cues;
                }
                var notes=await ExportWithRecovery(Export,()=>{
                    KillOffice();
                    if(File.Exists(pending))File.Delete(pending);
                    token.ThrowIfCancellationRequested();
                    StartOffice(converter);
                },token).ConfigureAwait(false);
                token.ThrowIfCancellationRequested();
                File.Move(pending,pdf,true);
                RememberNotes(digest,notes);
                return pdf;
            }
            finally{if(File.Exists(pending))File.Delete(pending);}
        }
        finally{officeGate.Release();}
    }
}
