// ServiceCenter integration, 2026-12-02. SPDX-License-Identifier: GPL-3.0-only
#if WINUI3
#nullable enable
using System;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using ServiceCenter.Telegram.Unigram;
using Telegram.Common;
using Telegram.Navigation;
using Telegram.Navigation.Services;
using Telegram.Td.Api;
using Telegram.Views.Popups;
using Telegram.ViewModels;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace Telegram.Services;

public static class ServiceCenterIntegration
{
    // A direct click applies to this message only, independently of group search settings.
    private static readonly System.Collections.Concurrent.ConcurrentDictionary<(int,long,long),byte> Opening=new();
    public static bool IsPresentation(MessageWithOwner? item,bool powerpoint=false) =>
        ServiceCenterSelection.Enabled && item is { Id: >0, SendingState: null, SelfDestructType: null,
            Content: MessageDocument { Document: { } doc } } &&
        SelectedPresentation.Supported(doc.FileName,powerpoint);

    private static (string Name,Telegram.Td.Api.File? File) Movie(MessageContent content)
    {
        if(content is MessageDocument doc && SelectedVideo.Supported(doc.Document.FileName))
            return (doc.Document.FileName,doc.Document.DocumentValue);
        if(content is MessageVideo v)
            return (SelectedVideo.Supported(v.Video.FileName)?v.Video.FileName:"Video.mp4",v.Video.VideoValue);
        return ("",null);
    }
    private static System.Collections.Generic.IEnumerable<string> Links(MessageContent content)
    {
        FormattedText? data=content switch
        {
            MessageText text=>text.Text,MessageVideo video=>video.Caption,MessageDocument doc=>doc.Caption,
            MessagePhoto photo=>photo.Caption,MessageAudio music=>music.Caption,_=>null
        };
        if(data==null||string.IsNullOrWhiteSpace(data.Text))yield break;
        if(SelectedVideo.ParseLink(data.Text) is string direct)yield return direct;
        foreach(var entity in data.Entities)
        {
            var url=entity.Type switch
            {
                TextEntityTypeTextUrl hidden=>hidden.Url,
                TextEntityTypeUrl when entity.Offset>=0&&entity.Length>0&&entity.Offset<=data.Text.Length-entity.Length=>data.Text.Substring(entity.Offset,entity.Length),
                _=>null
            };
            if(SelectedVideo.ParseLink(url) is string id)yield return id;
        }
    }
    private static (string Name,Telegram.Td.Api.File? File) Attachment(MessageContent content)
    {
        if(content is MessageDocument d && SelectedMaterial.Supported(d.Document.FileName))
            return (d.Document.FileName,d.Document.DocumentValue);
        if(content is MessagePhoto p && p.Photo.Sizes.OrderByDescending(x=>(long)x.Width*x.Height).FirstOrDefault() is {} photo)
            return ("Фото-"+photo.Photo.Id+".jpg",photo.Photo);
        if(content is MessageAudio a)
        {
            string suffix=a.Audio.MimeType switch{
                "audio/flac"=>".flac","audio/ogg"=>".ogg","audio/mp4"=>".m4a","audio/wav"=>".wav",
                "audio/aac"=>".aac","audio/mpeg"=>".mp3",_=>""};
            string name=SelectedMaterial.Supported(a.Audio.FileName)?a.Audio.FileName:"Audio-"+a.Audio.AudioValue.Id+suffix;
            if(SelectedMaterial.Supported(name))return (name,a.Audio.AudioValue);
        }
        return Movie(content);
    }

    private static async Task SaveMaterial(MessageWithOwner item,XamlRoot root,string kind,string data)
    {
        var service=item.ClientService;
        var key=(service.SessionId,item.ChatId,item.Id);
        if(!Opening.TryAdd(key,0))return;
        try
        {
            var initial=Attachment(item.Content);
            async Task Validate()
            {
                var message=await service.SendAsync(new GetMessage(key.ChatId,key.Id));
                var properties=await service.SendAsync(new GetMessageProperties(key.ChatId,key.Id));
                if(LifetimeService.Current.ActiveItem?.ClientService!=service||LifetimeService.Current.Passcode.IsLockscreenRequired||
                   properties is not MessageProperties {CanBeSaved:true}||message is not Message {SelfDestructType:null} current||
                   !(kind switch {
                      "youtube" or "musicLink"=>Links(current.Content).Contains(data),
                      "note"=>current.Content is MessageText text&&text.Text.Text==data,
                      "file" or "music"=>initial.File!=null&&Attachment(current.Content).File?.Id==initial.File.Id&&Attachment(current.Content).Name==initial.Name,
                      _=>false}))
                    throw new InvalidOperationException("Сообщение изменилось или защищено от сохранения.");
            }
            await Validate();
            if(kind is "file" or "music")
            {
                var file=initial.File!;
                if(!file.Local.IsDownloadingCompleted||!System.IO.File.Exists(file.Local.Path))
                {
                    if(await service.SendAsync(new DownloadFile(file.Id,32,0,0,true)) is not Telegram.Td.Api.File downloaded||
                       !downloaded.Local.IsDownloadingCompleted)throw new IOException("Не удалось загрузить материал.");
                    file=downloaded;
                    await Validate();
                }
                data=file.Local.Path;
            }
            await ServiceCenterSelection.MaterialAsync(new SelectedMaterial(key.SessionId,key.ChatId,key.Id,kind is "file" or "music"?initial.Name:"",data,kind));
        }
        catch(Exception error)
        {
            try{await new ContentDialog{XamlRoot=root,Title="Центр служения",Content=error.Message,CloseButtonText="Закрыть"}.ShowAsync();}
            catch(Exception ex){Logger.Exception(ex);}
        }
        finally{Opening.TryRemove(key,out _);}
    }

    public static void AddVideo(MenuFlyout menu,MessageWithOwner item,XamlRoot root)
    {
        if(!ServiceCenterSelection.Enabled||item is not {Id:>0,SendingState:null,SelfDestructType:null})return;
        void Save(string label,string kind,string value)
        {
            var button=new MenuFlyoutItem{Text=label};
            button.Click+=async(_,_)=>await SaveMaterial(item,root,kind,value);
            menu.Items.Add(button);
        }
        var attachment=Attachment(item.Content);
        if(attachment.File!=null)
        {
            Save("В материалы","file","");
            if(SelectedMaterial.MusicFile(attachment.Name))Save("В музыкальный плеер","music","");
        }
        if(item.Content is MessageText text&&text.Text.Text is {Length:>0 and <=4096} body&&!string.IsNullOrWhiteSpace(body)&&SelectedVideo.ParseLink(body)==null)
            Save("В материалы как заметку","note",body);
        void Add(string label,string? id)
        {
            var open=new MenuFlyoutItem{Text=label};
            open.Click+=async(_,_)=>await OpenVideo(item,root,id);
            menu.Items.Add(open);
        }
        if(Movie(item.Content).File!=null)Add("Открыть в видеоплеере",null);
        var ids=Links(item.Content).Distinct().ToArray();
        foreach(var id in ids)Save("YouTube в музыкальный плеер"+(ids.Length>1?" · "+id:""),"musicLink",id);
        foreach(var id in ids)Save("YouTube в материалы"+(ids.Length>1?" · "+id:""),"youtube",id);
        foreach(var id in ids)Add("Открыть YouTube в видеоплеере"+(ids.Length>1?" · "+id:""),id);
    }
    private static async Task OpenVideo(MessageWithOwner item,XamlRoot root,string? id)
    {
        var service=item.ClientService;
        var key=(service.SessionId,item.ChatId,item.Id);
        if(!Opening.TryAdd(key,0))return;
        try
        {
            var initial=Movie(item.Content);
            async Task Validate()
            {
                var message=await service.SendAsync(new GetMessage(key.ChatId,key.Id));
                var properties=await service.SendAsync(new GetMessageProperties(key.ChatId,key.Id));
                if(LifetimeService.Current.ActiveItem?.ClientService!=service||LifetimeService.Current.Passcode.IsLockscreenRequired||
                   properties is not MessageProperties {CanBeSaved:true}||message is not Message { SelfDestructType:null } current||
                   (id!=null?!Links(current.Content).Contains(id):initial.File==null||Movie(current.Content).File?.Id!=initial.File.Id))
                    throw new InvalidOperationException("Видео недоступно, изменено или защищено от сохранения.");
            }
            await Validate();
            var path="";
            if(id==null)
            {
                var file=initial.File!;
                if(!file.Local.IsDownloadingCompleted||!System.IO.File.Exists(file.Local.Path))
                {
                    if(await service.SendAsync(new DownloadFile(file.Id,32,0,0,true)) is not Telegram.Td.Api.File downloaded||
                       !downloaded.Local.IsDownloadingCompleted)throw new IOException("Не удалось загрузить видео.");
                    file=downloaded;
                    await Validate();
                }
                path=file.Local.Path;
            }
            await ServiceCenterSelection.VideoAsync(new SelectedVideo(key.SessionId,key.ChatId,key.Id,id==null?initial.Name:"",path,id));
        }
        catch(Exception error)
        {
            try{await new ContentDialog{XamlRoot=root,Title="Центр служения",Content=error.Message,CloseButtonText="Закрыть"}.ShowAsync();}
            catch(Exception ex){Logger.Exception(ex);}
        }
        finally{Opening.TryRemove(key,out _);}
    }
    public static void AddPowerPoint(MenuFlyout menu,MessageWithOwner item,XamlRoot root)
    {
        if(!IsPresentation(item,true))return;
        var open=new MenuFlyoutItem { Text="Открыть в PowerPoint" };
        open.Click+=async(_,_)=>await OpenPresentation(item,root,true);
        menu.Items.Add(open);
        var convert=new MenuFlyoutItem { Text="Преобразовать песню…" };
        convert.Click+=async(_,_)=>await OpenPresentation(item,root,convertSong:true);
        menu.Items.Add(convert);
    }

    public static async Task OpenPresentation(MessageWithOwner item,XamlRoot root,bool powerpoint=false,bool convertSong=false)
    {
        if(!IsPresentation(item,powerpoint||convertSong)||item.Content is not MessageDocument initial)return;
        var service=item.ClientService;
        var key=(service.SessionId,item.ChatId,item.Id);
        if(!Opening.TryAdd(key,0))return;
        try
        {
            bool Accessible()=>LifetimeService.Current.ActiveItem?.ClientService==service&&!LifetimeService.Current.Passcode.IsLockscreenRequired;
            if(!Accessible())throw new InvalidOperationException("Разблокируйте активный аккаунт Telegram.");
            async Task Validate()
            {
                var message=await service.SendAsync(new GetMessage(key.ChatId,key.Id));
                var properties=await service.SendAsync(new GetMessageProperties(key.ChatId,key.Id));
                if(!Accessible() || properties is not MessageProperties { CanBeSaved:true } ||
                   message is not Message { SelfDestructType:null, Content:MessageDocument current } ||
                   current.Document.DocumentValue.Id!=initial.Document.DocumentValue.Id || current.Document.FileName!=initial.Document.FileName)
                    throw new InvalidOperationException("Презентация удалена, изменилась или защищена от сохранения.");
            }
            await Validate();
            var file=initial.Document.DocumentValue;
            if(!file.Local.IsDownloadingCompleted || !System.IO.File.Exists(file.Local.Path))
            {
                if(await service.SendAsync(new DownloadFile(file.Id,32,0,0,true)) is not Telegram.Td.Api.File downloaded ||
                   !downloaded.Local.IsDownloadingCompleted)
                    throw new IOException("Не удалось загрузить презентацию из Telegram.");
                file=downloaded;
                await Validate();
            }
            await ServiceCenterSelection.PresentAsync(new SelectedPresentation(key.SessionId,key.ChatId,key.Id,initial.Document.FileName,file.Local.Path,powerpoint,convertSong));
        }
        catch(Exception error)
        {
            try{await new ContentDialog{XamlRoot=root,Title="Центр служения",Content=error.Message,CloseButtonText="Закрыть"}.ShowAsync();}
            catch(Exception ex){Logger.Exception(ex);}
        }
        finally{Opening.TryRemove(key,out _);}
    }
    private static readonly CancellationTokenSource Lifetime=new();
    private static bool _started;
    public static void Start(WindowContext window)
    {
        if(_started||!ServiceCenterSelection.Enabled)return;
        if(!int.TryParse(Environment.GetEnvironmentVariable("SERVICECENTER_UNIGRAM_PARENT"),out int owner)||owner<=0)return;
        string name=Environment.GetEnvironmentVariable("SERVICECENTER_UNIGRAM_PIPE")!;
        _started=true;
        _=new ClientCommandServer(name,owner,(command,token)=>Execute(window,command,token)).Run(Lifetime.Token);
        AppDomain.CurrentDomain.ProcessExit+=(_,_)=>Lifetime.Cancel();
    }
    private static async Task<JsonElement> Execute(WindowContext window,ClientCommand command,CancellationToken token)
    {
        CommandProtocol.Validate(command);
        var service=await window.Dispatcher.DispatchAsync(()=>LifetimeService.Current.ActiveItem?.ClientService as ClientService).ConfigureAwait(false)
            ??throw new InvalidOperationException("Аккаунт Telegram ещё не готов.");
        if(command.Kind=="tdRequest")
        {
            string json=await service.RequestServiceCenterAsync(command.Data.GetRawText(),token).ConfigureAwait(false);
            using var document=JsonDocument.Parse(json);return document.RootElement.Clone();
        }
        if(service.AuthorizationState is not AuthorizationStateReady)throw new InvalidOperationException("Сначала войдите в Telegram.");
        if(command.Kind.StartsWith("assistant",StringComparison.Ordinal))
            return await service.AssistantCommand(window,command,token).ConfigureAwait(false);
        if(command.Kind=="openJarvisChat")
        {
            var bot=command.Data.Deserialize<OpenJarvisChat>(BridgeProtocol.JsonOptions)!;
            if(await service.SendAsync(new SearchPublicChat(bot.Username)).ConfigureAwait(false) is not Chat { Type: ChatTypePrivate person } chat||
                person.UserId!=bot.BotId||service.GetUser(person.UserId)?.Type is not UserTypeBot)
                throw new InvalidOperationException("Проверьте имя и ID бота в настройках Джарвиса.");
            token.ThrowIfCancellationRequested();
            command=CommandProtocol.Create("openNoticeChat",new OpenNoticeChat(service.SessionId,chat.Id));
        }
        if(command.Kind=="openNoticeChat")
        {
            var target=command.Data.Deserialize<OpenNoticeChat>(BridgeProtocol.JsonOptions)!;
            await window.Dispatcher.DispatchAsync(()=>
            {
                if(service.SessionId!=target.Account || LifetimeService.Current.ActiveItem?.ClientService!=service ||
                   LifetimeService.Current.Passcode.IsLockscreenRequired)throw new InvalidOperationException("Откройте нужный аккаунт Telegram.");
                var navigation=window.GetNavigationService()??throw new InvalidOperationException("Telegram ещё не готов.");
                navigation.NavigateToChat(target.ChatId,force:false);
                ServiceCenterWindow.FocusPanel(new IntPtr(window.Handle));
            }).ConfigureAwait(false);
            return JsonSerializer.SerializeToElement(new{accepted=true});
        }
        if(command.Kind=="shareMaterial")
        {
            var item=command.Data.Deserialize<ShareMaterial>(BridgeProtocol.JsonOptions)!;
            if(item.Path!=null&&!System.IO.File.Exists(item.Path))throw new FileNotFoundException("Материал недоступен.");
            await window.Dispatcher.DispatchAsync(()=>{
                if(LifetimeService.Current.ActiveItem?.ClientService!=service||LifetimeService.Current.Passcode.IsLockscreenRequired)
                    throw new InvalidOperationException("Разблокируйте активный аккаунт Telegram.");
                _=Share(window,item.Path==null?Array.Empty<string>():new[]{item.Path},item.Text);
            }).ConfigureAwait(false);
            return JsonSerializer.SerializeToElement(new{accepted=true});
        }
        var files=command.Data.Deserialize<SendOriginalFiles>(BridgeProtocol.JsonOptions)!;
        foreach(string path in files.Paths)if(!System.IO.File.Exists(path))throw new FileNotFoundException("Исходная презентация больше недоступна.",path);
        await window.Dispatcher.DispatchAsync(()=>{_ = Share(window,files.Paths);}).ConfigureAwait(false);
        return JsonSerializer.SerializeToElement(new{accepted=true,count=files.Paths.Length});
    }
    private static async Task Share(WindowContext window,string[] paths,string? text=null)
    {
        var navigation=window.GetNavigationService();
        try
        {
            var contents=text!=null?new InputMessageContent[]{new InputMessageText(new FormattedText(text,Array.Empty<TextEntity>()),new LinkPreviewOptions{IsDisabled=true},false)}:paths.Select(path=>(InputMessageContent)new InputMessageDocument(new InputDocument(new InputFileLocal(path),null,true),null)).ToArray();
            await navigation.ShowPopupAsync(new ChooseChatsPopup(),new ChooseChatsConfigurationPostMessages(contents));
        }
        catch(Exception error){await navigation.ShowPopupAsync(error.Message,"Центр служения",primary:"Закрыть");}
    }
}

public partial class ClientService
{
    // Only retain messages arriving after the delegated question, in this exact account.
    private sealed class Exchange(Delegation request)
    {
        public readonly Delegation Job=request;
        public readonly long Until=Environment.TickCount64+3600000;
        public readonly System.Collections.Generic.List<string> Lines=new();
        public string State="pending";
        public long PendingId;
        public bool Identified;
    }
    private readonly System.Collections.Generic.Dictionary<long, Exchange> _serviceExchanges = new();
    private readonly object _exchangeGuard=new();

    private void TrackServiceCenterReply(Telegram.Td.Api.Object update)
    {
        if(update is not (UpdateNewMessage or UpdateMessageSendSucceeded or UpdateMessageSendFailed))return;
        lock(_exchangeGuard)
        {
            long chatId=update switch{UpdateNewMessage n=>n.Message.ChatId,UpdateMessageSendSucceeded s=>s.Message.ChatId,
                UpdateMessageSendFailed f=>f.Message.ChatId,_=>0};
            if(!_serviceExchanges.TryGetValue(chatId,out var task))return;
            if(Environment.TickCount64>=task.Until){_serviceExchanges.Remove(chatId);return;}
            long chat=task.Job.Contact.ChatId;
            bool Matches(Message m,long old)=>m.ChatId==chat&&m.IsOutgoing&&
                (task.PendingId!=0?old==task.PendingId:m.Content is MessageText t&&t.Text.Text==task.Job.Question);
            if(task.State=="pending")
            {
                if(update is UpdateMessageSendSucceeded sent&&Matches(sent.Message,sent.OldMessageId))task.State="sent";
                if(update is UpdateMessageSendFailed failed&&Matches(failed.Message,failed.OldMessageId))task.State="failed";
            }
            if(task.State!="sent"||update is not UpdateNewMessage {Message:var msg}||msg.ChatId!=chat||
                msg.IsOutgoing||msg.SelfDestructType!=null||msg.SenderId is not MessageSenderUser user||
                user.UserId!=chat||task.Lines.Count>=12)return;
            string body=msg.Content switch
            {
                MessageText text=>text.Text.Text,
                MessageDocument doc=>"📎 "+doc.Document.FileName+" "+doc.Caption?.Text,
                MessagePhoto photo=>"📷 "+photo.Caption?.Text,
                MessageVoiceNote=>"🎙 Голосовое сообщение",
                _=>"📎 Вложение в Telegram"
            };
            if(!string.IsNullOrWhiteSpace(body))task.Lines.Add(body[..Math.Min(body.Length,4096)]);
        }
    }

    private AssistantContact? Contact(long id)
    {
        var chat=GetChat(id);
        if(chat?.Type is not ChatTypePrivate person||person.UserId!=id||id==Options.MyId||
           GetUser(id)?.Type is not UserTypeRegular||string.IsNullOrWhiteSpace(chat.Title))return null;
        return new AssistantContact(SessionId,Options.MyId,id,chat.Title);
    }

    internal async Task<JsonElement> AssistantCommand(WindowContext window,ClientCommand command,CancellationToken token)
    {
        async Task EnsureActive()
        {
            token.ThrowIfCancellationRequested();
            if(!await window.Dispatcher.DispatchAsync(()=>LifetimeService.Current.ActiveItem?.ClientService==this&&
               !LifetimeService.Current.Passcode.IsLockscreenRequired&&AuthorizationState is AuthorizationStateReady))
                throw new InvalidOperationException("Разблокируйте нужный аккаунт Telegram.");
        }
        await EnsureActive();
        var json=BridgeProtocol.JsonOptions;
        if(command.Kind=="assistantContacts")
        {
            var query=command.Data.Deserialize<ContactSearch>(json)!;
            if(await SendAsync(new SearchChats(query.Query,null,80)) is not Chats chats)throw new InvalidOperationException("Поиск недоступен.");
            await EnsureActive();
            return JsonSerializer.SerializeToElement(chats.ChatIds.Select(Contact).OfType<AssistantContact>().Take(20).ToArray(),json);
        }
        if(command.Kind=="assistantHistory")
        {
            var query=command.Data.Deserialize<PrivateHistory>(json)!;
            if(Contact(query.Contact.ChatId)!=query.Contact)throw new InvalidOperationException("Выберите чат заново.");
            if(await SendAsync(new GetChatHistory(query.Contact.ChatId,0,0,query.Count,false)) is not Messages messages)
                throw new InvalidOperationException("Переписка недоступна.");
            await EnsureActive();
            var lines=messages.MessagesValue.Where(m=>m.ChatId==query.Contact.ChatId&&m.SelfDestructType==null&&
                m.SendingState==null&&m.Content is MessageText).Take(query.Count).Select(m=>{
                    string value=((MessageText)m.Content).Text.Text;
                    return new PrivateLine(m.IsOutgoing,m.Date,value[..Math.Min(1600,value.Length)]);
                }).Reverse().ToArray();
            return JsonSerializer.SerializeToElement(lines,json);
        }
        async Task<Message> Ask(long chat,string text)
        {
            var content=new InputMessageText(new FormattedText(text,Array.Empty<TextEntity>()),new LinkPreviewOptions{IsDisabled=true},false);
            await EnsureActive();
            if(await SendAsync(new SendMessage(chat,null,null,null,content)) is not Message m||m.SendingState is MessageSendingStateFailed)
                throw new InvalidOperationException("Telegram отклонил сообщение.");
            return m;
        }
        if(command.Kind=="assistantDelegate")
        {
            var request=command.Data.Deserialize<Delegation>(json)!;
            if(Contact(request.Contact.ChatId)!=request.Contact)throw new InvalidOperationException("Выберите получателя заново.");
            var active=new Exchange(request);
            lock(_exchangeGuard)
            {
                foreach(var old in _serviceExchanges.Where(p=>p.Value.Until<=Environment.TickCount64).Select(p=>p.Key).ToArray())
                    _serviceExchanges.Remove(old);
                if(_serviceExchanges.Count>=5||_serviceExchanges.ContainsKey(request.Contact.ChatId)||
                    _serviceExchanges.Values.Any(e=>e.Job.TaskId==request.TaskId))
                    throw new InvalidOperationException("Чат уже занят поручением или достигнут лимит.");
                _serviceExchanges.Add(request.Contact.ChatId,active);
            }
            try
            {
                var result=await Ask(request.Contact.ChatId,request.Question);
                lock(_exchangeGuard)
                {
                    active.PendingId=result.Id;
                    if(result.SendingState==null)active.State="sent";
                    return JsonSerializer.SerializeToElement(new TaskUpdate(active.State,Array.Empty<string>()),json);
                }
            }
            catch{lock(_exchangeGuard){if(_serviceExchanges.TryGetValue(request.Contact.ChatId,out var e)&&e==active)_serviceExchanges.Remove(request.Contact.ChatId);}throw;}
        }
        var ticket=command.Data.Deserialize<TaskTicket>(json)!;
        long target;
        lock(_exchangeGuard)
        {
            if(_serviceExchanges.Values.FirstOrDefault(e=>e.Job.TaskId==ticket.TaskId) is not {} active||ticket.Owner!=Options.MyId||
                ticket.Account!=SessionId||Environment.TickCount64>=active.Until)
                throw new InvalidOperationException("Поручение истекло или выбран другой аккаунт.");
            if(command.Kind=="assistantEnd")_serviceExchanges.Remove(active.Job.Contact.ChatId);
            if(command.Kind!="assistantIdentify")
                return JsonSerializer.SerializeToElement(new TaskUpdate(active.State,active.Lines.ToArray()),json);
            if(active.Identified||active.Lines.Count==0)throw new InvalidOperationException("Ответ уже дан.");
            active.Identified=true;
            target=active.Job.Contact.ChatId;
        }
        await Ask(target,"Я ИИ-помощник. Пишу по поручению оператора «Центра служения».");
        return JsonSerializer.SerializeToElement(true);
    }
    internal Task<string> RequestServiceCenterAsync(string json,CancellationToken token)=>_client.RequestServiceCenterAsync(json,token);
}
#endif
