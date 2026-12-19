// SPDX-License-Identifier: GPL-3.0-only
using System.IO;
using ServiceCenter.Comparison;

namespace ServiceCenter;

internal sealed record SongInput(string Name,string? File=null,string? Lyrics=null,string Folder="")
{
    public override string ToString()=>File==null?Name:Path.Combine(Folder,Path.GetFileName(File));
    public Task<SongText> Read(CancellationToken token)=>File==null?Task.FromResult(SongText.Parse(Lyrics??"")):SongText.FromFile(File,token);
}
internal sealed record SongResult(string Source,string? File,string Template,int Count,string? Error,bool Key=false)
{
    public override string ToString()=>Error!=null?"!   "+Source+" · "+Error:Template+"   ·   "+Path.GetFileName(File)+"   ·   "+Count;
}
internal static class SongBatch
{
    public static SongInput[] FromFolder(string root,string destination,CancellationToken token)
    {
        root=Path.GetFullPath(root);destination=Path.GetFullPath(destination);
        var options=new EnumerationOptions{RecurseSubdirectories=true,AttributesToSkip=FileAttributes.ReparsePoint,IgnoreInaccessible=true};
        var result=new List<SongInput>();
        foreach(string path in Directory.EnumerateFiles(root,"*",options))
        {
            token.ThrowIfCancellationRequested();
            if(!SongComparison.Supported(path)||Path.GetFileName(path).StartsWith("~$"))continue;
            if(MaterialFiles.Under(path,Path.Combine(destination,"Зал"))||MaterialFiles.Under(path,Path.Combine(destination,"Хромакей")))continue;
            var folder=Path.GetRelativePath(root,Path.GetDirectoryName(path)!);
            result.Add(new(Path.GetFileNameWithoutExtension(path),path,null,folder=="."?"":folder));
        }
        return result.OrderBy(x=>x.File,StringComparer.OrdinalIgnoreCase).ToArray();
    }
    public static string SafeName(string name)
    {
        name=string.Concat(name.Trim().Select(c=>Path.GetInvalidFileNameChars().Contains(c)?' ':c)).TrimEnd(' ','.');
        if(name.Length>145)name=name[..145].TrimEnd();
        if(name=="")throw new InvalidDataException("Введите название песни / Введіть назву пісні");
        return name;
    }
    public static async Task<List<SongResult>> Run(SongInput[] inputs,SongTemplate[] styles,string destination,
        IProgress<(int Index,string Name)>? progress,CancellationToken token)
    {
        var reports=new List<SongResult>();
        var decks=new List<SongDeck>();
        try
        {
            foreach(var style in styles)decks.Add(new SongDeck(style));
            for(int i=0;i<inputs.Length;i++)
            {
                if(token.IsCancellationRequested)break;
                var item=inputs[i];
                progress?.Report((i+1,item.Name));
                var staged=new List<(string Temp,string Folder,string Template,int Count,bool Key)>();
                try
                {
                    string name=SafeName(item.Name);
                    var song=await item.Read(token).ConfigureAwait(false);
                    for(int k=0;k<styles.Length;k++)
                    {
                        var root=Path.Combine(destination,styles[k].Key?"Хромакей":"Зал");
                        var folder=Path.GetFullPath(Path.Combine(root,item.Folder));
                        if(!MaterialFiles.Under(folder,Path.GetFullPath(root)))throw new InvalidDataException(item.Folder);
                        Directory.CreateDirectory(folder);
                        var temp=Path.Combine(folder,"~$"+Guid.NewGuid().ToString("N")+".tmp");
                        staged.Add((temp,folder,styles[k].Name,0,styles[k].Key));
                        var count=decks[k].Save(temp,song,token).Count;
                        staged[k]=(temp,folder,styles[k].Name,count,styles[k].Key);
                    }
                    token.ThrowIfCancellationRequested();
                    // Choose the same unused suffix for both files. Never replace an existing copy.
                    int version=1;
                    string file=name+".pptx";
                    while(staged.Any(s=>File.Exists(Path.Combine(s.Folder,file))||Directory.Exists(Path.Combine(s.Folder,file))))
                        file=name+" ("+(++version)+").pptx";
                    foreach(var entry in staged)
                    {
                        string path=Path.Combine(entry.Folder,file);
                        File.Move(entry.Temp,path);
                        reports.Add(new(item.ToString(),path,entry.Template,entry.Count,null,entry.Key));
                    }
                }
                catch(OperationCanceledException)when(token.IsCancellationRequested){break;}
                catch(Exception ex){reports.Add(new(item.ToString(),null,"",0,ex.Message));}
                finally{foreach(var entry in staged)if(File.Exists(entry.Temp))File.Delete(entry.Temp);}
            }
            return reports;
        }
        finally{foreach(var deck in decks)deck.Dispose();}
    }
}
