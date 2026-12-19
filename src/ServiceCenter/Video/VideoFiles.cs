// SPDX-License-Identifier: GPL-3.0-only
using System.IO;
using ServiceCenter.Telegram.Unigram;

namespace ServiceCenter;

public static class VideoFiles
{
    public static string Link(string id)=>SelectedVideo.ValidId(id)?"https://www.youtube.com/watch?v="+id:throw new InvalidDataException();
    public static string Title(string source)=>SelectedVideo.ParseLink(source) is string id?"YouTube · "+id:Path.GetFileNameWithoutExtension(source);
    public static bool IsPath(string? source)=>!string.IsNullOrWhiteSpace(source)&&Path.IsPathFullyQualified(source)&&SelectedVideo.Supported(Path.GetFileName(source));
    public static void Normalize(AppState state)
    {
        var items=state.VideoPlaylist??[];
        string? chosen=state.VideoIndex>=0&&state.VideoIndex<items.Count?items[state.VideoIndex]:null;
        state.VideoPlaylist=[];
        foreach(string item in items)
            if(SelectedVideo.ParseLink(item) is string id)Add(state,Link(id));
            else if(IsPath(item))Add(state,item);
        if(chosen!=null&&SelectedVideo.ParseLink(chosen) is string key)chosen=Link(key);
        int index=state.VideoPlaylist.IndexOf(chosen??"");
        state.VideoIndex=index>=0?index:state.VideoPlaylist.Count==0?-1:0;
    }
    public static int Add(AppState state,string source)
    {
        bool online=SelectedVideo.ParseLink(source)!=null;
        if(!online&&!IsPath(source))throw new InvalidDataException();
        int index=state.VideoPlaylist.FindIndex(item=>string.Equals(item,source,online?StringComparison.Ordinal:StringComparison.OrdinalIgnoreCase));
        if(index>=0)return index;
        state.VideoPlaylist.Add(source);
        return state.VideoPlaylist.Count-1;
    }
    // Copy a Telegram attachment only after an explicit choice. Never expose a partial file to the player.
    public static async Task<string> Import(string root,SelectedVideo item,CancellationToken token)
    {
        if(!item.Valid())throw new InvalidDataException();
        if(item.YoutubeId!=null)return Link(item.YoutubeId);
        string folder=Path.Combine(root,"videos",$"{item.Account}_{item.ChatId}_{item.MessageId}");
        Directory.CreateDirectory(folder);
        var info=new FileInfo(item.Source);
        if(!info.Exists||info.Length==0||info.Attributes.HasFlag(FileAttributes.ReparsePoint))throw new InvalidDataException();
        folder=Path.Combine(folder,info.LastWriteTimeUtc.Ticks.ToString(System.Globalization.CultureInfo.InvariantCulture));
        Directory.CreateDirectory(folder);
        string dest=Path.Combine(folder,item.Name);
        if(File.Exists(dest)&&new FileInfo(dest).Length==info.Length)return dest;
        string temp=Path.Combine(folder,Guid.NewGuid().ToString("N")+".part");
        try
        {
            await using(var input=new FileStream(info.FullName,FileMode.Open,FileAccess.Read,FileShare.Read,131072,true))
            await using(var output=new FileStream(temp,FileMode.CreateNew,FileAccess.Write,FileShare.None,131072,true))
                await input.CopyToAsync(output,token).ConfigureAwait(false);
            token.ThrowIfCancellationRequested();
            File.Move(temp,dest,true);
            return dest;
        }
        finally{if(File.Exists(temp))File.Delete(temp);}
    }
}
