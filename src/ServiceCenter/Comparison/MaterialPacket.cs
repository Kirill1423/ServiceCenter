// SPDX-License-Identifier: GPL-3.0-only
using System.IO;
using System.Security.Cryptography;
using ServiceCenter.Telegram.Unigram;

namespace ServiceCenter.Comparison;

// Only the base name travels across the network. Paths, commands and queue bindings are local.
internal sealed record MaterialPacket(Guid Id,MaterialKind Kind,string Title,string Name="",long Size=0,string Hash="",
    string Body="",string? Translation=null,BiblePlace[]? Places=null,MaterialVerse[]? Verses=null)
{
    internal bool IsFile=>Kind is MaterialKind.Presentation or MaterialKind.Video or MaterialKind.Picture or MaterialKind.Pdf;
    internal const long MaxSize=8L*1024*1024*1024;
    internal static bool Allowed(MaterialItem item,AppState state)
    {
        if(item.Kind is MaterialKind.Announcement or MaterialKind.Note or MaterialKind.Scripture)return true;
        if(item.Kind is MaterialKind.YouTube or MaterialKind.Video)
        {
            var sources=state.MusicPlaylists.SelectMany(p=>p.Tracks).Concat(state.SongTracks.Values)
                .Concat(state.SavedQueues.SelectMany(q=>q.Tracks.Values)).Append(state.MusicTrack);
            if(sources.Any(s=>s!=null&&Same(s,item.Source)))return false;
            if(item.Kind==MaterialKind.YouTube)return SelectedVideo.ParseLink(item.Source)!=null;
        }
        if(item.Kind is not (MaterialKind.Presentation or MaterialKind.Video or MaterialKind.Picture or MaterialKind.Pdf))return false;
        try{return MaterialFiles.Classify(item.Source)==item.Kind;}catch(NotSupportedException){return false;}
    }
    static bool Same(string x,string y)
    {
        if(string.Equals(x,y,StringComparison.OrdinalIgnoreCase))return true;
        var id=SelectedVideo.ParseLink(y);
        return id!=null&&id==SelectedVideo.ParseLink(x);
    }
    internal static MaterialPacket Create(MaterialItem item,long size=0,string hash="")
    {
        var packet=new MaterialPacket(Guid.NewGuid(),item.Kind,item.Title);
        if(packet.IsFile)packet=packet with{Name=Path.GetFileName(item.Source),Size=size,Hash=hash};
        else if(item.Kind==MaterialKind.Scripture)packet=packet with{Translation=item.Translation,Places=item.Places.ToArray(),Verses=item.ReceivedVerses};
        else packet=packet with{Body=item.Kind==MaterialKind.YouTube?SelectedVideo.ParseLink(item.Source)??"":item.Body};
        packet.Validate();
        return packet;
    }
    static bool Text(string? s,int length)=>!string.IsNullOrWhiteSpace(s)&&s.Length<=length&&!s.Contains('\0');
    static InvalidDataException Invalid()=>new("Неподдерживаемый материал / Непідтримуваний матеріал");
    internal void Validate()
    {
        if(Id==Guid.Empty||!Text(Title,512)||Name==null||Hash==null||Body==null)throw Invalid();
        if(IsFile)
        {
            if(Size is <=0 or >MaxSize||Hash.Length!=64||!Hash.All(char.IsAsciiHexDigit)||Body!=""||
                !SelectedMaterial.Supported(Name)||Name!=Name.Trim()||Name!=Path.GetFileName(Name)||
                MaterialFiles.Classify(Name)!=Kind)throw Invalid();
            string stem=Name.Split('.')[0].TrimEnd().ToUpperInvariant();
            if(stem is "" or "CON" or "PRN" or "AUX" or "NUL" or "CONIN$" or "CONOUT$"||
                stem.Length==4&&(stem.StartsWith("COM")||stem.StartsWith("LPT"))&&"0123456789¹²³".Contains(stem[3]))throw Invalid();
        }
        else if(Size!=0||Name!=""||Hash!=""||!(Kind switch{
            MaterialKind.Note=>Text(Body,4096),
            MaterialKind.Announcement=>Text(Body,1200),
            MaterialKind.YouTube=>SelectedVideo.ValidId(Body),
            MaterialKind.Scripture=>Body==""&&Text(Translation,256)&&Places is {Length:>0 and <=500}&&
                Verses?.Length==Places.Length&&Places.All(p=>p!=null&&Text(p.Book,128)&&p.Chapter>0&&p.Verse>0)&&
                Verses.All(v=>v!=null&&Text(v.Reference,512)&&Text(v.Text,8192)),
            _=>false}))throw Invalid();
        if(Kind!=MaterialKind.Scripture&&(Translation!=null||Places!=null||Verses!=null))throw Invalid();
    }
    internal async Task<MaterialItem> Receive(Stream input,string folder,CancellationToken token)
    {
        Validate();
        if(Kind==MaterialKind.YouTube)return MaterialCatalog.YouTube("https://youtu.be/"+Body,Title);
        var item=new MaterialItem{Kind=Kind,Title=Title,Body=Body,Translation=Translation,Places=Places?.ToList()??[],ReceivedVerses=Verses};
        if(!IsFile)return item;
        folder=Path.GetFullPath(folder);
        Directory.CreateDirectory(folder);
        if(File.GetAttributes(folder).HasFlag(FileAttributes.ReparsePoint))throw Invalid();
        string temp=Path.Combine(folder,Guid.NewGuid().ToString("N")+".partial");
        try
        {
            using var digest=IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
            await using(var output=new FileStream(temp,FileMode.CreateNew,FileAccess.Write,FileShare.None,65536,true))
            {
                byte[] buffer=new byte[131072];
                long left=Size;
                using var timeout=CancellationTokenSource.CreateLinkedTokenSource(token);
                while(left>0)
                {
                    timeout.CancelAfter(TimeSpan.FromSeconds(60));
                    int n=await input.ReadAsync(buffer.AsMemory(0,(int)Math.Min(buffer.Length,left)),timeout.Token);
                    if(n==0)throw new EndOfStreamException();
                    digest.AppendData(buffer,0,n);
                    await output.WriteAsync(buffer.AsMemory(0,n),timeout.Token);
                    left-=n;
                }
            }
            if(!CryptographicOperations.FixedTimeEquals(digest.GetHashAndReset(),Convert.FromHexString(Hash)))throw Invalid();
            for(int index=1;index<=10000;index++)
            {
                token.ThrowIfCancellationRequested();
                string name=index==1?Name:Path.GetFileNameWithoutExtension(Name)+" ("+index+")"+Path.GetExtension(Name);
                var path=Path.GetFullPath(Path.Combine(folder,name));
                if(!MaterialFiles.Under(path,folder))throw Invalid();
                if(Directory.Exists(path))continue;
                if(!File.Exists(path))File.Move(temp,path);
                else if(File.GetAttributes(path).HasFlag(FileAttributes.ReparsePoint)||new FileInfo(path).Length!=Size||
                    !string.Equals(await PresentationLoader.DigestAsync(path,token),Hash,StringComparison.OrdinalIgnoreCase))continue;
                item.Source=path;item.Copied=true;
                return item;
            }
            throw Invalid();
        }
        finally{if(File.Exists(temp))File.Delete(temp);}
    }
}
