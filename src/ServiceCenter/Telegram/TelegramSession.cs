using System.Collections.Concurrent;
using System.IO;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using static ServiceCenter.Telegram.TgJson;

namespace ServiceCenter.Telegram;
public sealed record TelegramChat(long Id,string Title,bool SongScope,long Order=0,int Unread=0)
{
    public override string ToString()=>Title+(Unread>0?$"  ({Unread})":"");
    public static TelegramChat Read(JsonNode node)=>new(node.Num("id"),node.Str("title"),node["type"].Type() is "chatTypeBasicGroup" or "chatTypeSupergroup",node.Rows("positions").Select(p=>p.Num("order")).DefaultIfEmpty().Max(),(int)node.Num("unread_count"));
}
public sealed record TelegramMessage(long ChatId,long Id,string Text,string Kind,string Name,int FileId,bool Secret,bool Outgoing,DateTime Date,long SenderId,string State)
{
    public bool Presentation=>Kind=="messageDocument"&&LibraryService.Supported(Name);
    public string Summary=>(Outgoing?"Вы: ":"")+(Text.Length>0?Text:Name.Length>0?Name:Kind switch{"messageSticker"=>"Стикер","messagePhoto"=>"Фото","messageVideo"=>"Видео","messageAnimation"=>"GIF","messageAudio"=>"Аудио",_=>"Сообщение"});
    public static TelegramMessage Read(JsonNode node)
    {
        var c=node["content"];string kind=c.Type(),name="",text=c?["text"].Str("text")??"";JsonNode? file=null;
        if(text=="")text=c?["caption"].Str("text")??"";
        if(kind=="messagePhoto"){file=c?["photo"].Rows("sizes").LastOrDefault()?["photo"];name="Фото.jpg";}
        foreach(var key in new[]{"document","video","animation","audio","voice_note","video_note","sticker"})
        {
            if(c?[key] is not JsonNode media)continue;
            file=media[key];name=media.Str("file_name");
            if(key=="sticker"){name=media["format"].Type() switch{"stickerFormatTgs"=>"Стикер.tgs","stickerFormatWebm"=>"Стикер.webm",_=>"Стикер.webp"};text=media.Str("emoji");}
            if(name=="")name=key+"."+(key is "video" or "video_note"?"mp4":"ogg");break;
        }
        bool secret=c.Flag("is_secret")||node["self_destruct_type"]!=null;
        long sender=node["sender_id"].Num("user_id");if(sender==0)sender=node["sender_id"].Num("chat_id");
        return new(node.Num("chat_id"),node.Num("id"),text??"",kind,name,(int)file.Num("id"),secret,node.Flag("is_outgoing"),DateTimeOffset.FromUnixTimeSeconds(node.Num("date")).LocalDateTime,sender,node["sending_state"].Type());
    }
}
public sealed class TelegramSession: IAsyncDisposable
{
    readonly ITelegramWire wire;readonly string directory;readonly TelegramCredentials credentials;readonly bool ownsAuthorization;
    ConcurrentDictionary<long,TelegramChat> chats=new();
    public ConcurrentDictionary<long,TelegramChat> Chats=>Volatile.Read(ref chats);
    public ConcurrentDictionary<long,string> Users{get;}=new();
    public ConcurrentDictionary<long,long> ReadOutbox{get;}=new();
    public JsonObject Authorization{get;private set;}=Call("authorizationStateWaitTdlibParameters");
    public bool Ready=>Authorization.Type()=="authorizationStateReady";
    public event Action<JsonObject>? Updated;
    public event Action<string>? Failed;
    public TelegramSession(ITelegramWire wire,string directory,TelegramCredentials credentials,bool ownsAuthorization=true)
    {this.wire=wire;this.directory=directory;this.credentials=credentials;this.ownsAuthorization=ownsAuthorization;wire.Updated+=OnUpdate;}
    public void Start()=>wire.Start();
    public Task<JsonObject> Request(string type,CancellationToken cancellation=default,params (string,object?)[] fields)=>wire.Request(Call(type,fields),cancellation);
    void OnUpdate(JsonObject node)
    {
        switch(node.Type())
        {
            case "serviceCenterGroupsSnapshot":Interlocked.Exchange(ref chats,new(node.Rows("chats").Select(n=>TelegramChat.Read(n)).Select(c=>new KeyValuePair<long,TelegramChat>(c.Id,c))));break;
            case "updateAuthorizationState":
                Authorization=(JsonObject)node["authorization_state"]!.DeepClone();
                if(ownsAuthorization&&Authorization.Type()=="authorizationStateWaitTdlibParameters")_ = Initialize();
                break;
            case "updateNewChat":var chat=TelegramChat.Read(node["chat"]!);Chats[chat.Id]=chat;break;
            case "updateChatTitle":if(Chats.TryGetValue(node.Num("chat_id"),out var title))Chats[title.Id]=title with{Title=node.Str("title")};break;
            case "updateChatPosition":if(Chats.TryGetValue(node.Num("chat_id"),out var position))Chats[position.Id]=position with{Order=node["position"].Num("order")};break;
            case "updateChatLastMessage":if(Chats.TryGetValue(node.Num("chat_id"),out var last))Chats[last.Id]=last with{Order=node.Rows("positions").Select(p=>p.Num("order")).DefaultIfEmpty(last.Order).Max()};break;
            case "updateChatReadInbox":if(Chats.TryGetValue(node.Num("chat_id"),out var unread))Chats[unread.Id]=unread with{Unread=(int)node.Num("unread_count")};break;
            case "updateChatReadOutbox":ReadOutbox[node.Num("chat_id")]=node.Num("last_read_outbox_message_id");break;
            case "updateUser":var user=node["user"]!;Users[user.Num("id")]=(user.Str("first_name")+" "+user.Str("last_name")).Trim();break;
        }
        Updated?.Invoke(node);
    }
    async Task Initialize()
    {
        try
        {
            Directory.CreateDirectory(directory);
            await Request("setTdlibParameters",default,("use_test_dc",false),("database_directory",Path.Combine(directory,"database")),("files_directory",Path.Combine(directory,"files")),("database_encryption_key",credentials.DatabaseKey),("use_file_database",true),("use_chat_info_database",true),("use_message_database",true),("use_secret_chats",false),("api_id",credentials.ApiId),("api_hash",credentials.ApiHash),("system_language_code","ru"),("device_model",BuildInfo.Product+" · Windows"),("system_version",Environment.OSVersion.VersionString),("application_version",BuildInfo.Version)).ConfigureAwait(false);
        }
        catch(Exception ex){Failed?.Invoke(ex.Message);}
    }
    public async Task LoadChats(CancellationToken cancellation=default)
    {
        foreach(string list in new[]{"chatListMain","chatListArchive"})
            try{await Request("loadChats",cancellation,("chat_list",Call(list)),("limit",100)).ConfigureAwait(false);}catch(TelegramException ex)when(ex.Code==404){}
    }
    public async Task<IReadOnlyList<TelegramMessage>> History(long chat,long from=0,CancellationToken cancellation=default)
    {
        var result=await Request("getChatHistory",cancellation,("chat_id",chat),("from_message_id",from),("offset",0),("limit",50),("only_local",false)).ConfigureAwait(false);
        return result.Rows("messages").Select(TelegramMessage.Read).OrderBy(m=>m.Id).ToArray();
    }
    public async Task<(IReadOnlyList<TelegramMessage> Messages,long Next)> Search(long chat,string query,long from=0,bool documents=false,CancellationToken cancellation=default)
    {
        if(!Chats.ContainsKey(chat))throw new ArgumentException("Чат недоступен.");
        var result=await Request("searchChatMessages",cancellation,("chat_id",chat),("topic_id",null),("query",query),("sender_id",null),("from_message_id",from),("offset",0),("limit",100),("filter",documents?Call("searchMessagesFilterDocument"):null)).ConfigureAwait(false);
        return (result.Rows("messages").Select(TelegramMessage.Read).ToArray(),result.Num("next_from_message_id"));
    }
    public Task<JsonObject> SendText(long chat,string text,CancellationToken cancellation=default)=>Request("sendMessage",cancellation,("chat_id",chat),("input_message_content",Call("inputMessageText",("text",Call("formattedText",("text",text),("entities",Array.Empty<object>()))),("clear_draft",false))));
    public Task<JsonObject> SendFile(long chat,string path,bool asDocument=true,CancellationToken cancellation=default)
    {
        if(!File.Exists(path))throw new FileNotFoundException("Файл не найден.",path);
        var file=Call("inputFileLocal",("path",Path.GetFullPath(path)));string ext=Path.GetExtension(path).ToLowerInvariant();
        JsonObject content=asDocument?Call("inputMessageDocument",("document",Call("inputDocument",("document",file),("disable_content_type_detection",true)))):
            ext is ".jpg" or ".jpeg" or ".png"?Call("inputMessagePhoto",("photo",Call("inputPhoto",("photo",file)))):
            ext==".gif"?Call("inputMessageAnimation",("animation",Call("inputAnimation",("animation",file)))):
            ext==".mp4"?Call("inputMessageVideo",("video",Call("inputVideo",("video",file),("supports_streaming",true)))):
            ext is ".webp" or ".tgs" or ".webm"?Call("inputMessageSticker",("sticker",Call("inputSticker",("sticker",file)))):
            Call("inputMessageDocument",("document",Call("inputDocument",("document",file),("disable_content_type_detection",true))));
        return Request("sendMessage",cancellation,("chat_id",chat),("input_message_content",content));
    }
    public async Task Forward(TelegramMessage message,long destination,CancellationToken cancellation=default)
    {
        var properties=await Request("getMessageProperties",cancellation,("chat_id",message.ChatId),("message_id",message.Id)).ConfigureAwait(false);
        if(!properties.Flag("can_be_forwarded"))throw new InvalidOperationException("Это сообщение нельзя пересылать.");
        await Request("forwardMessages",cancellation,("chat_id",destination),("from_chat_id",message.ChatId),("message_ids",new[]{message.Id}),("send_copy",false),("remove_caption",false)).ConfigureAwait(false);
    }
    public async Task<string> Download(TelegramMessage message,bool export,CancellationToken cancellation=default)
    {
        if(message.FileId==0||message.Secret)throw new InvalidOperationException("Для этого сообщения загрузка недоступна.");
        if(export)
        {
            var current=TelegramMessage.Read(await Request("getMessage",cancellation,("chat_id",message.ChatId),("message_id",message.Id)).ConfigureAwait(false));
            if(current.FileId!=message.FileId||current.Secret)throw new InvalidOperationException("Сообщение изменилось. Выберите вложение заново.");
            var properties=await Request("getMessageProperties",cancellation,("chat_id",message.ChatId),("message_id",message.Id)).ConfigureAwait(false);
            if(!properties.Flag("can_be_saved"))throw new InvalidOperationException("Автор запретил сохранение этого сообщения.");
        }
        try
        {
            var file=await Request("downloadFile",cancellation,("file_id",message.FileId),("priority",16),("offset",0),("limit",0),("synchronous",false)).ConfigureAwait(false);
            while(!file["local"].Flag("is_downloading_completed"))
            {
                await Task.Delay(400,cancellation).ConfigureAwait(false);
                file=await Request("getFile",cancellation,("file_id",message.FileId)).ConfigureAwait(false);
                if(!file["local"].Flag("can_be_downloaded")&&!file["local"].Flag("is_downloading_completed"))throw new IOException("Файл больше недоступен в Telegram.");
            }
            string path=file["local"].Str("path");if(!File.Exists(path))throw new IOException("Загруженный файл не найден.");return path;
        }
        catch(OperationCanceledException){try{await Request("cancelDownloadFile",default,("file_id",message.FileId),("only_if_pending",false)).ConfigureAwait(false);}catch{}throw;}
    }
    public async Task<string> ImportPresentation(TelegramMessage message,CancellationToken cancellation=default)
    {
        if(!message.Presentation)throw new InvalidDataException("Выберите презентацию PPTX, PPT или PDF.");
        string source=await Download(message,true,cancellation).ConfigureAwait(false);cancellation.ThrowIfCancellationRequested();
        var item=new Unigram.SelectedPresentation(0,message.ChatId,message.Id,message.Name,source,false);
        return await Task.Run(()=>PresentationFiles.Cache(directory,item,cancellation),cancellation).ConfigureAwait(false);
    }
    public async ValueTask DisposeAsync(){wire.Updated-=OnUpdate;await wire.DisposeAsync().ConfigureAwait(false);}
}

public sealed record SongCandidate(string Title,string Source,string Name,string? Path,TelegramMessage? Message,double Score);
public sealed record SongSearchResult(IReadOnlyList<SongCandidate> Candidates,bool Limited,IReadOnlyList<string> Errors);
public static partial class TelegramSongs
{
    [GeneratedRegex(@"^\s*(?:[\d]+[\.)\-:]\s*|[•●▪*–—\-]\s*)")]private static partial Regex Bullet();
    [GeneratedRegex(@"[^\p{L}\p{N}\s]")]private static partial Regex Punctuation();
    public static string Normalize(string text)=>string.Join(' ',Punctuation().Replace(text.ToLowerInvariant().Replace('ё','е').Replace('’','\'')," ").Split((char[]?)null,StringSplitOptions.RemoveEmptyEntries));
    public static IReadOnlyList<string> Extract(string text)=>text.Split('\n').Select(line=>Bullet().Replace(line.Trim(),"").Trim().Trim('"','«','»')).Where(line=>line.Length>=2&&line.Length<=180&&!line.EndsWith(':')&&!Regex.IsMatch(line,@"^https?://",RegexOptions.IgnoreCase)&&!Regex.IsMatch(line,@"^(список песен|песни на|пісні на|служение|служіння)\b",RegexOptions.IgnoreCase)).Distinct(StringComparer.OrdinalIgnoreCase).Take(100).ToArray();
    public static double Match(string title,string name)
    {
        string a=Normalize(title),b=Normalize(Bullet().Replace(Path.GetFileNameWithoutExtension(name),""));if(a==b)return 1;
        var words=a.Split(' ',StringSplitOptions.RemoveEmptyEntries);if(words.Length==0)return 0;
        var other=b.Split(' ',StringSplitOptions.RemoveEmptyEntries).ToHashSet();double common=words.Count(other.Contains)/(double)Math.Max(words.Length,other.Count);
        if(a.Length>200||b.Length>200)return common;
        int length=Math.Max(a.Length,b.Length);if(Math.Abs(a.Length-b.Length)>Math.Max(1,length/4))return common;
        Span<int> previous=stackalloc int[201],previous2=stackalloc int[201],current=stackalloc int[201];for(int j=0;j<=b.Length;j++)previous[j]=j;
        for(int i=1;i<=a.Length;i++)
        {
            current[0]=i;
            for(int j=1;j<=b.Length;j++)
            {
                current[j]=Math.Min(previous[j]+1,Math.Min(current[j-1]+1,previous[j-1]+(a[i-1]==b[j-1]?0:1)));
                if(i>1&&j>1&&a[i-1]==b[j-2]&&a[i-2]==b[j-1])current[j]=Math.Min(current[j],previous2[j-2]+1);
            }
            var spare=previous2;previous2=previous;previous=current;current=spare;
        }
        int edits=previous[b.Length];
        return edits<=Math.Max(1,length/4)?Math.Max(common,.95-edits/(double)Math.Max(1,length)):common;
    }
    public static async Task<SongSearchResult> Find(TelegramSession session,IEnumerable<string> titles,IEnumerable<long> selected,Func<string,IEnumerable<Song>> local,CancellationToken cancellation,Action<string>? progress=null)
    {
        // Never broaden to private chats, global search, or unselected channels.
        var scopes=selected.Distinct().Where(id=>session.Chats.TryGetValue(id,out var chat)&&chat.SongScope).ToArray();
        var rows=new List<SongCandidate>();bool limited=false;var errors=new List<string>();var documents=new Dictionary<(long,long),TelegramMessage>();
        foreach(long chat in scopes)
        {
            // Only attachment metadata is read. This permits typo matching without downloading files.
            // The cap bounds work for unusually large channels; the UI reports an incomplete scan.
            long from=0;int pages=0;
            try
            {
                do
                {
                    cancellation.ThrowIfCancellationRequested();progress?.Invoke("Чтение названий вложений: "+session.Chats[chat].Title+" · "+(pages*100));
                    var result=await session.Search(chat,"",from,true,cancellation).ConfigureAwait(false);
                    foreach(var message in result.Messages.Where(m=>m.Presentation&&!m.Secret))documents[(chat,message.Id)]=message;
                    if(result.Next==from){from=0;break;}from=result.Next;pages++;
                }while(from!=0&&pages<200);
                limited|=from!=0;
            }
            catch(TelegramException ex){errors.Add(session.Chats[chat].Title+": "+ex.Message);}
            catch(TimeoutException){errors.Add(session.Chats[chat].Title+": Telegram не ответил вовремя.");}
        }
        foreach(string title in titles.Distinct(StringComparer.OrdinalIgnoreCase))
        {
            cancellation.ThrowIfCancellationRequested();
            rows.AddRange(documents.Values.Select(message=>new SongCandidate(title,session.Chats[message.ChatId].Title,message.Name,null,message,Match(title,message.Name))).Where(r=>r.Score>=.3).OrderByDescending(r=>r.Score));
            cancellation.ThrowIfCancellationRequested();
            rows.AddRange(local(title).Where(song=>!song.Missing).Select(song=>new SongCandidate(title,"Папки презентаций",song.Title,song.Path,null,Match(title,song.Title))).OrderByDescending(r=>r.Score));
        }
        return new(rows,limited,errors);
    }
}
