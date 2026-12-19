// SPDX-License-Identifier: GPL-3.0-only
using System.IO;
using System.Text.Json.Nodes;
using static ServiceCenter.Telegram.TgJson;
namespace ServiceCenter.Telegram.Unigram;

public sealed class UnigramWire(UnigramCommands commands,Func<long,bool> selected):ITelegramWire
{
    readonly CancellationTokenSource lifetime=new();readonly SemaphoreSlim refreshing=new(1,1);
    Task? polling;string authorization="";bool groupsLoaded;
    long lastResponse=-1;
    public bool Responsive
    {
        get{long tick=Interlocked.Read(ref lastResponse);return tick>=0&&Environment.TickCount64-tick<15000;}
    }
    readonly TaskCompletionSource groupsReady=new(TaskCreationOptions.RunContinuationsAsynchronously);
    public Task EnsureGroups(CancellationToken token)=>groupsReady.Task.WaitAsync(token);
    public event Action<JsonObject>? Updated;
    public void Start()=>polling??=Poll();
    public async Task<JsonObject> Request(JsonObject request,CancellationToken cancellation=default)
    {
        if(request.Type() is "searchChatMessages" or "getMessage" or "getMessageProperties")
            if(!selected(request.Num("chat_id")))throw new InvalidOperationException("Поиск доступен только в отмеченных группах и каналах.");
        using var cancel=CancellationTokenSource.CreateLinkedTokenSource(cancellation,lifetime.Token);
        System.Text.Json.JsonElement reply;
        try{reply=await commands.Send("tdRequest",request,cancel.Token).ConfigureAwait(false);}
        catch(Exception error)when(error is IOException or InvalidDataException){throw new TelegramException(503,"Соединение с Telegram прервано: "+error.Message);}
        var result=JsonNode.Parse(reply.GetRawText()) as JsonObject??throw new InvalidDataException("Некорректный ответ Telegram.");
        Interlocked.Exchange(ref lastResponse,Environment.TickCount64);
        if(result.Type()=="error")throw new TelegramException((int)result.Num("code"),result.Str("message"));
        return result;
    }
    async Task Poll()
    {
        while(!lifetime.IsCancellationRequested)
        {
            try
            {
                var state=await Request(Call("getAuthorizationState"),lifetime.Token).ConfigureAwait(false);
                if(authorization!=state.Type())
                {
                    authorization=state.Type();groupsLoaded=false;
                    Updated?.Invoke(Call("updateAuthorizationState",("authorization_state",state)));
                }
                if(authorization=="authorizationStateReady"&&!groupsLoaded){await RefreshGroups(lifetime.Token).ConfigureAwait(false);groupsLoaded=true;}
            }
            catch(OperationCanceledException)when(lifetime.IsCancellationRequested){break;}
            catch(Exception error){Updated?.Invoke(Call("serviceCenterConnectionError",("message",error.Message)));}
            try{await Task.Delay(1500,lifetime.Token).ConfigureAwait(false);}catch(OperationCanceledException){break;}
        }
    }
    public async Task RefreshGroups(CancellationToken token)
    {
        await refreshing.WaitAsync(token).ConfigureAwait(false);
        try
        {
            var ids=new HashSet<long>();
            foreach(string list in new[]{"chatListMain","chatListArchive"})
            {
                for(int page=0;page<20;page++)
                {
                    try{await Request(Call("loadChats",("chat_list",Call(list)),("limit",500)),token).ConfigureAwait(false);}
                    catch(TelegramException error)when(error.Code==404){break;}
                }
                var result=await Request(Call("getChats",("chat_list",Call(list)),("limit",10000)),token).ConfigureAwait(false);
                foreach(var id in (result["chat_ids"] as JsonArray)?.OfType<JsonNode>()??[])
                    if(long.TryParse(id.ToString(),out long value))ids.Add(value);
            }
            var groups=new List<JsonObject>();
            foreach(long id in ids)
            {
                token.ThrowIfCancellationRequested();var chat=await Request(Call("getChat",("chat_id",id)),token).ConfigureAwait(false);
                if(chat["type"].Type() is "chatTypeBasicGroup" or "chatTypeSupergroup")groups.Add(chat);
            }
            Updated?.Invoke(Call("serviceCenterGroupsSnapshot",("chats",groups)));
            groupsReady.TrySetResult();
        }
        finally{refreshing.Release();}
    }
    public async ValueTask DisposeAsync()
    {
        lifetime.Cancel();groupsReady.TrySetCanceled();if(polling!=null)await polling.ConfigureAwait(false);await refreshing.WaitAsync().ConfigureAwait(false);refreshing.Dispose();lifetime.Dispose();
    }
}
