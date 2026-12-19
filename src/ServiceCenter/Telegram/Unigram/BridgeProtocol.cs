// SPDX-License-Identifier: GPL-3.0-only
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Threading;
using System.Threading.Tasks;

namespace ServiceCenter.Telegram.Unigram;

// The client owns its Telegram session. The host exchanges commands and selected
// message text, never a copy of the account database or authentication secrets.
public sealed record BridgePacket(int Version,string Kind,Guid RequestId,JsonElement Data);
public sealed record ClientHello(int ProcessId,long WindowHandle);
public sealed record ChatNotice(int Account,long ChatId,int Id,string Title,string Body,string? Photo,bool Removed=false);
public sealed record OpenNoticeChat(int Account,long ChatId);
public sealed record SelectedPresentation(int Account,long ChatId,long MessageId,string Name,string LocalFile,bool PowerPoint,bool ConvertSong=false)
{
    public static bool Supported(string? name,bool powerpoint=false)
    {
        if(string.IsNullOrWhiteSpace(name)||name.Length>255||name.StartsWith("~$")||name.IndexOfAny(Path.GetInvalidFileNameChars())>=0)return false;
        var ext=Path.GetExtension(name).ToLowerInvariant();
        return ext is ".pptx" or ".ppt" || (!powerpoint && ext==".pdf");
    }
}
public sealed record SelectedVideo(int Account,long ChatId,long MessageId,string Name,string Source,string? YoutubeId)
{
    public static bool Supported(string? name)=>!string.IsNullOrWhiteSpace(name)&&name.Length<=255&&
        name.IndexOfAny(Path.GetInvalidFileNameChars())<0&&Path.GetExtension(name).ToLowerInvariant() is ".mp4" or ".webm" or ".m4v" or ".mov" or ".mkv" or ".avi" or ".wmv" or ".mpg" or ".mpeg";
    public static bool ValidId(string? id)=>id is { Length:11 } && id.All(c=>char.IsAsciiLetterOrDigit(c)||c=='_'||c=='-');
    public static string? ParseLink(string? text)
    {
        if(string.IsNullOrWhiteSpace(text)||text.Length>4096)return null;
        string raw=text.Trim();
        if(!raw.Contains("://"))raw="https://"+raw;
        if(!Uri.TryCreate(raw,UriKind.Absolute,out var link)||link.Scheme is not ("https" or "http")||
           !link.IsDefaultPort||link.UserInfo!=""||link.HostNameType!=UriHostNameType.Dns)return null;
        var parts=link.AbsolutePath.Trim('/').Split('/');
        string? id=null;
        if(link.Host is "youtu.be" or "www.youtu.be" && parts.Length==1)id=parts[0];
        else if(link.Host is "youtube.com" or "m.youtube.com" or "music.youtube.com" or "www.youtube.com" or "www.youtube-nocookie.com")
        {
            if(parts.Length==2&&parts[0] is "shorts" or "live" or "embed")id=parts[1];
            if(parts.Length==1&&parts[0]=="watch")id=link.Query.TrimStart('?').Split('&').FirstOrDefault(x=>x.StartsWith("v=",StringComparison.Ordinal))?[2..];
        }
        return ValidId(id)?id:null;
    }
    public bool Valid()=> Account>=0 && ChatId!=0 && MessageId>0 && (YoutubeId!=null
        ? ValidId(YoutubeId)&&Source==""&&Name==""
        : Supported(Name)&&!string.IsNullOrWhiteSpace(Source)&&Source.Length<=4096&&Path.IsPathFullyQualified(Source)&&
          char.IsAsciiLetter(Source[0])&&Source[1]==':'&&Source.IndexOf(':',2)<0);
}
public sealed record SelectedMaterial(int Account,long ChatId,long MessageId,string Name,string PathOrText,string Kind)
{
    public static bool Supported(string? name)=> !string.IsNullOrWhiteSpace(name)&&name.Length<=255&&
        !name.StartsWith("~$")&&name.IndexOfAny(Path.GetInvalidFileNameChars())<0&&
        (SelectedPresentation.Supported(name)||SelectedVideo.Supported(name)||Path.GetExtension(name).ToLowerInvariant() is
            ".mp3" or ".wav" or ".flac" or ".ogg" or ".m4a" or ".aac" or ".wma" or ".aif" or ".aiff" or
            ".png" or ".jpg" or ".jpeg" or ".bmp" or ".tif" or ".tiff");
    public static bool MusicFile(string? name)=>Supported(name)&&(SelectedVideo.Supported(name)||Path.GetExtension(name!).ToLowerInvariant() is
        ".mp3" or ".wav" or ".flac" or ".ogg" or ".m4a" or ".aac" or ".wma" or ".aif" or ".aiff");
    public static bool Local(string? path)=>path is {Length:>3 and <=4096}&&Path.IsPathFullyQualified(path)&&
        char.IsAsciiLetter(path[0])&&path[1]==':'&&path.IndexOf(':',2)<0&&path.IndexOf('\0')<0;
    public bool Valid()=>Account>=0&&ChatId!=0&&MessageId>0&&!string.IsNullOrWhiteSpace(PathOrText)&&
        (Kind switch {
            "music"=>MusicFile(Name)&&Local(PathOrText),
            "file"=>Supported(Name)&&Local(PathOrText),
            "youtube" or "musicLink"=>Name==""&&SelectedVideo.ValidId(PathOrText),
            "note"=>Name==""&&PathOrText.Length<=4096,
            _=>false
        });
}
public sealed record SelectedSongMessage(long ChatId,long MessageId,string Text);
public sealed record SendOriginalFiles(string[] Paths);
public sealed record BridgeReply(bool Success,string? Error);

public static class BridgeProtocol
{
    public const int Version=1;
    public const int MaxCharacters=65536;
    public static readonly JsonSerializerOptions JsonOptions=new()
    {
        PropertyNamingPolicy=JsonNamingPolicy.CamelCase,
        PropertyNameCaseInsensitive=false,
        UnmappedMemberHandling=JsonUnmappedMemberHandling.Disallow,
        MaxDepth=16
    };
    static readonly HashSet<string> Kinds=new(StringComparer.Ordinal){"hello","findSongs","sendOriginalFiles","reply","shutdown","chatNotice","presentation","video","material"};
    public static BridgePacket Create<T>(string kind,Guid requestId,T data)=>Validate(new(Version,kind,requestId,JsonSerializer.SerializeToElement(data,JsonOptions)));
    public static BridgePacket Parse(string line)
    {
        if(line.Length>MaxCharacters)throw new InvalidDataException("Unigram bridge packet exceeds the size limit.");
        return Validate(JsonSerializer.Deserialize<BridgePacket>(line,JsonOptions)??throw new InvalidDataException("Empty Unigram bridge packet."));
    }
    public static T Payload<T>(BridgePacket packet)=>packet.Data.Deserialize<T>(JsonOptions)??throw new InvalidDataException("Missing Unigram bridge payload.");
    static BridgePacket Validate(BridgePacket packet)
    {
        if(packet.Version!=Version||!Kinds.Contains(packet.Kind)||packet.RequestId==Guid.Empty)throw new InvalidDataException("Unsupported Unigram bridge packet.");
        switch(packet.Kind)
        {
            case "hello":var hello=Payload<ClientHello>(packet);if(hello.ProcessId<=0||hello.WindowHandle==0)throw new InvalidDataException("Invalid client window.");break;
            case "findSongs":var message=Payload<SelectedSongMessage>(packet);if(message.ChatId==0||message.MessageId==0||string.IsNullOrWhiteSpace(message.Text)||message.Text.Length>16384)throw new InvalidDataException("Invalid selected message.");break;
            case "video":if(!Payload<SelectedVideo>(packet).Valid())throw new InvalidDataException("Invalid video selection.");break;
            case "material":if(!Payload<SelectedMaterial>(packet).Valid())throw new InvalidDataException("Invalid material.");break;
            case "presentation":
                var attachment=Payload<SelectedPresentation>(packet);
                if(attachment.Account<0||attachment.ChatId==0||attachment.MessageId<=0||(attachment.PowerPoint&&attachment.ConvertSong)||!SelectedPresentation.Supported(attachment.Name,attachment.PowerPoint||attachment.ConvertSong)||
                   string.IsNullOrWhiteSpace(attachment.LocalFile)||attachment.LocalFile.Length>4096||!Path.IsPathFullyQualified(attachment.LocalFile)||
                   !char.IsAsciiLetter(attachment.LocalFile[0])||attachment.LocalFile[1]!=':'||attachment.LocalFile.IndexOf(':',2)>=0)
                    throw new InvalidDataException("Invalid presentation attachment.");
                break;
            case "chatNotice":
                var notice=Payload<ChatNotice>(packet);
                if(notice.Account<0||notice.ChatId==0||notice.Id<=0||notice.Title is null or {Length:>256}||notice.Body is null or {Length:>512}||notice.Photo?.Length>2048)throw new InvalidDataException("Invalid chat notification.");
                break;
            case "sendOriginalFiles":
                var files=Payload<SendOriginalFiles>(packet);
                if(files.Paths==null||files.Paths.Length is <1 or >100||files.Paths.Any(path=>string.IsNullOrWhiteSpace(path)||!Path.IsPathFullyQualified(path)||!new[]{".pptx",".ppt",".pdf"}.Contains(Path.GetExtension(path).ToLowerInvariant())))throw new InvalidDataException("Invalid presentation paths.");
                break;
            case "reply":_ =Payload<BridgeReply>(packet);break;
        }
        return packet;
    }
    public static async Task Write(StreamWriter writer,BridgePacket packet,CancellationToken cancellation)
    {
        string text=JsonSerializer.Serialize(Validate(packet),JsonOptions);if(text.Length>MaxCharacters)throw new InvalidDataException("Unigram bridge packet exceeds the size limit.");
        await writer.WriteLineAsync(text.AsMemory(),cancellation).ConfigureAwait(false);await writer.FlushAsync(cancellation).ConfigureAwait(false);
    }
    public static async Task<BridgePacket?> Read(StreamReader reader,CancellationToken cancellation)
    {
        var text=new StringBuilder();var character=new char[1];
        while(await reader.ReadAsync(character.AsMemory(),cancellation).ConfigureAwait(false)!=0)
        {
            if(character[0]=='\n')return Parse(text.ToString().TrimEnd('\r'));
            if(text.Length>=MaxCharacters)throw new InvalidDataException("Unigram bridge packet exceeds the size limit.");text.Append(character[0]);
        }
        if(text.Length!=0)throw new EndOfStreamException("Incomplete Unigram bridge packet.");return null;
    }
}
