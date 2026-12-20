// SPDX-License-Identifier: GPL-3.0-only
using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Net;
using System.Net.Http;
using System.Security.Cryptography;
using ServiceCenter.Updates;

namespace ServiceCenter.Components;

// Only catalog entries compiled into the application can be installed.
internal sealed record ComponentPackage(string Id,string Version,string Source,long Length,string Hash,string Entry,long Expanded)
{
    internal bool Archive=>Entry.EndsWith(".exe",StringComparison.Ordinal);
    internal static readonly ComponentPackage Engine=new("ollama","0.40.24",
        "https://github.com/ollama/ollama/releases/download/v0.40.24/ollama-windows-amd64.zip",1784363396,
        "FACD06D85FF7375A14E8F32A0B32295357A8325500090B7768AB3D3B05DBDA7D","ollama.exe",6_500_000_000);
    internal static readonly ComponentPackage Speech=new("speech","0.31.5",
        "https://github.com/Kirill1423/ServiceCenter/releases/download/v0.31.5/ServiceCenter-SpeechSender-0.31.5.zip",158548989,
        "B8FFD4070514F83C4EAB54914506E144B3C9571CB064D85C92516904B197BEE7","ServiceCenter.SpeechSender.exe",600_000_000);
    static ComponentPackage Whisper(string name,long size,string hash)=>new("whisper-"+name,"1",
        "https://huggingface.co/ggerganov/whisper.cpp/resolve/5359861c739e955e79d9a303bcbc70fb988958b1/ggml-"+name+".bin",
        size,hash,"ggml-"+name+".bin",size);
    internal static readonly ComponentPackage Base=Whisper("base",147951465,"60ED5BC3DD14EEA856493D334349B405782DDCAF0028D4B5DF4088345FBA2EFE");
    internal static readonly ComponentPackage Small=Whisper("small",487601967,"1BE3A9B2063867B937E64E2EC7483364A79917E157FA98C5D94B5C1FFFEA987B");
    internal static readonly ComponentPackage[] All=[Engine,Speech,Base,Small];
}

internal sealed class ComponentFiles(string root,HttpClient? client=null)
{
    static readonly HttpClient network=new(new HttpClientHandler{AllowAutoRedirect=false,UseCookies=false}){Timeout=Timeout.InfiniteTimeSpan};
    internal string Root{get;}=Path.GetFullPath(root);
    string Folder(ComponentPackage p)=>Path.Combine(Root,p.Id);
    internal string Entry(ComponentPackage p)=>Path.Combine(Folder(p),p.Entry);
    internal string Part(ComponentPackage p)=>Path.Combine(Root,p.Id+"-"+p.Hash+".part");
    internal long Pending(ComponentPackage p)=>File.Exists(Part(p))?new FileInfo(Part(p)).Length:0;
    internal string? Version(ComponentPackage p)
    {
        string marker=Path.Combine(Folder(p),".servicecenter");
        if(!File.Exists(marker)||!File.Exists(Entry(p)))return null;
        var lines=File.ReadAllLines(marker);
        return lines.Length>=2&&lines[0]==p.Id?lines[1]:null;
    }
    internal long Size(ComponentPackage p)
    {
        if(Version(p)==null)return 0;
        var lines=File.ReadAllLines(Path.Combine(Folder(p),".servicecenter"));
        return lines.Length>=3&&long.TryParse(lines[2],out long size)?size:
            new DirectoryInfo(Folder(p)).EnumerateFiles("*",new EnumerationOptions{RecurseSubdirectories=true,AttributesToSkip=FileAttributes.ReparsePoint}).Sum(f=>f.Length);
    }

    internal static bool Allowed(Uri url)=>url.Scheme==Uri.UriSchemeHttps&&url.IsDefaultPort&&url.UserInfo==""&&
        (url.Host is "github.com" or "objects.githubusercontent.com" or "release-assets.githubusercontent.com" or "huggingface.co"
            ||url.Host.EndsWith(".hf.co",StringComparison.OrdinalIgnoreCase));
    async Task<HttpResponseMessage> Open(ComponentPackage p,long start,CancellationToken ct)
    {
        var url=new Uri(p.Source);
        for(int i=0;i<6;i++)
        {
            if(!Allowed(url))throw new InvalidDataException();
            using var message=new HttpRequestMessage(HttpMethod.Get,url);
            message.Headers.UserAgent.ParseAdd("ServiceCenter/"+BuildInfo.Version);
            if(start>0)message.Headers.Range=new(start,null);
            using var limit=CancellationTokenSource.CreateLinkedTokenSource(ct);
            limit.CancelAfter(30000);
            var response=await (client??network).SendAsync(message,HttpCompletionOption.ResponseHeadersRead,limit.Token);
            if(response.StatusCode is HttpStatusCode.OK or HttpStatusCode.PartialContent)return response;
            using(response)
            {
                if((int)response.StatusCode is >=300 and <400&&response.Headers.Location is {} next)url=new Uri(url,next);
                else throw new HttpRequestException("HTTP "+(int)response.StatusCode);
            }
        }
        throw new InvalidDataException();
    }
    async Task Fetch(ComponentPackage p,IProgress<TransferStatus> progress,CancellationToken ct)
    {
        long start=Pending(p);
        if(start>p.Length){File.Delete(Part(p));start=0;}
        if(start==p.Length)return;
        using var response=await Open(p,start,ct);
        ct.ThrowIfCancellationRequested();
        if(response.StatusCode==HttpStatusCode.OK)start=0;
        else
        {
            var range=response.Content.Headers.ContentRange;
            if(range?.From!=start||range.To!=p.Length-1||range.Length!=p.Length)throw new InvalidDataException();
        }
        if(response.Content.Headers.ContentLength is long length&&length!=p.Length-start)throw new InvalidDataException();
        await using var input=await response.Content.ReadAsStreamAsync(ct);
        ct.ThrowIfCancellationRequested();
        await using var output=new FileStream(Part(p),start==0?FileMode.Create:FileMode.Append,FileAccess.Write,FileShare.Read,131072,true);
        if(output.Length!=start)throw new IOException();
        var buffer=new byte[131072];
        var clock=Stopwatch.StartNew();
        long last=-500;
        using var stall=CancellationTokenSource.CreateLinkedTokenSource(ct);
        while(true)
        {
            stall.CancelAfter(45000);
            var n=await input.ReadAsync(buffer,stall.Token);
            if(n==0)break;
            if(output.Position+n>p.Length)throw new InvalidDataException();
            await output.WriteAsync(buffer.AsMemory(0,n),ct);
            if(clock.ElapsedMilliseconds-last>=300||output.Position==p.Length)
            {
                last=clock.ElapsedMilliseconds;
                progress.Report(new(output.Position,p.Length,(output.Position-start)/Math.Max(.01,clock.Elapsed.TotalSeconds)));
            }
        }
        if(output.Length!=p.Length)throw new EndOfStreamException();
    }

    static void CheckPath(string path)
    {
        if((Directory.Exists(path)||File.Exists(path))&&(File.GetAttributes(path)&FileAttributes.ReparsePoint)!=0)
            throw new IOException("Linked folder");
    }
    void Recover(ComponentPackage p)
    {
        CheckPath(Root);CheckPath(Folder(p));CheckPath(Part(p));
        string old=Folder(p)+".old";
        CheckPath(old);
        if(Directory.Exists(old))
        {
            if(!File.Exists(Path.Combine(old,".servicecenter")))throw new IOException();
            if(!Directory.Exists(Folder(p)))Directory.Move(old,Folder(p));
            else if(Version(p)!=null)Directory.Delete(old,true);
        }
    }
    internal void Remove(ComponentPackage p)
    {
        Recover(p);
        if(Version(p)!=null)Directory.Delete(Folder(p),true);
        File.Delete(Part(p));
    }
    internal async Task Install(ComponentPackage p,IProgress<TransferStatus> progress,CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        Directory.CreateDirectory(Root);Recover(p);
        if(Directory.Exists(Folder(p))&&Version(p)==null)throw new IOException("Unmanaged directory");
        var drive=new DriveInfo(Path.GetPathRoot(Root)!);
        if(drive.AvailableFreeSpace<Math.Max(0,p.Length-Pending(p))+p.Expanded+64_000_000)
            throw new IOException("Недостаточно места / Недостатньо місця");
        await Fetch(p,progress,ct);
        string hash;
        await using(var stream=File.OpenRead(Part(p)))hash=Convert.ToHexString(await SHA256.HashDataAsync(stream,ct));
        if(hash!=p.Hash){File.Delete(Part(p));throw new InvalidDataException("SHA-256");}
        string stage=Folder(p)+".new-"+Guid.NewGuid().ToString("N"),old=Folder(p)+".old";
        Directory.CreateDirectory(stage);
        try
        {
            if(p.Archive)
            {
                using var archive=ZipFile.OpenRead(Part(p));
                if(archive.Entries.Sum(e=>e.Length)>p.Expanded)throw new InvalidDataException();
                foreach(var e in archive.Entries)
                {
                    ct.ThrowIfCancellationRequested();
                    string path=Path.GetFullPath(Path.Combine(stage,e.FullName));
                    if(!path.StartsWith(stage+Path.DirectorySeparatorChar,StringComparison.OrdinalIgnoreCase)||e.FullName.Contains(':'))
                        throw new InvalidDataException();
                    if(e.Name==""){Directory.CreateDirectory(path);continue;}
                    Directory.CreateDirectory(Path.GetDirectoryName(path)!);
                    await using var source=e.Open();
                    await using var dest=new FileStream(path,FileMode.CreateNew,FileAccess.Write,FileShare.None,131072,true);
                    await source.CopyToAsync(dest,ct);
                }
            }
            else File.Copy(Part(p),Path.Combine(stage,p.Entry));
            if(!File.Exists(Path.Combine(stage,p.Entry)))throw new InvalidDataException();
            long size=new DirectoryInfo(stage).EnumerateFiles("*",SearchOption.AllDirectories).Sum(f=>f.Length);
            File.WriteAllLines(Path.Combine(stage,".servicecenter"),[p.Id,p.Version,size.ToString()]);
            ct.ThrowIfCancellationRequested();
            if(Directory.Exists(Folder(p)))Directory.Move(Folder(p),old);
            try{Directory.Move(stage,Folder(p));}
            catch{if(Directory.Exists(old))Directory.Move(old,Folder(p));throw;}
            File.Delete(Part(p));
            if(Directory.Exists(old))Directory.Delete(old,true);
        }
        finally{if(Directory.Exists(stage))Directory.Delete(stage,true);}
    }
}
