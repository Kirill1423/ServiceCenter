using System.Collections.Concurrent;
using System.Runtime.InteropServices;
using System.Text.Json.Nodes;

namespace ServiceCenter.Telegram;

public static class TgJson
{
    public static JsonObject Call(string type, params (string, object?)[] fields)
    {
        var node=new JsonObject{["@type"]=type};
        foreach(var (key,value) in fields)node[key]=value is JsonNode json?json.DeepClone():System.Text.Json.JsonSerializer.SerializeToNode(value);
        return node;
    }
    public static string Str(this JsonNode? node,string key)=>node?[key]?.ToString()??"";
    public static long Num(this JsonNode? node,string key)=>long.TryParse(node.Str(key),out var value)?value:0;
    public static bool Flag(this JsonNode? node,string key)=>node.Str(key)=="true";
    public static string Type(this JsonNode? node)=>node.Str("@type");
    public static IEnumerable<JsonNode> Rows(this JsonNode? node,string key)=>(node?[key] as JsonArray)?.OfType<JsonNode>()??[];
}
public sealed class TelegramException(int code,string message):Exception(code==406?"Telegram отклонил запрос.":message)
{
    public int Code{get;}=code;
}
public interface ITelegramWire:IAsyncDisposable
{
    event Action<JsonObject>? Updated;
    void Start();
    Task<JsonObject> Request(JsonObject request,CancellationToken cancellation=default);
}

// The receive loop owns the pointers returned by TDLib; no pointer escapes the loop.
public sealed class TelegramWire:ITelegramWire
{
    [DllImport("tdjson",CallingConvention=CallingConvention.Cdecl)]static extern IntPtr td_json_client_create();
    [DllImport("tdjson",CallingConvention=CallingConvention.Cdecl)]static extern void td_json_client_send(IntPtr client,[MarshalAs(UnmanagedType.LPUTF8Str)]string request);
    [DllImport("tdjson",CallingConvention=CallingConvention.Cdecl)]static extern IntPtr td_json_client_receive(IntPtr client,double timeout);
    [DllImport("tdjson",CallingConvention=CallingConvention.Cdecl)]static extern IntPtr td_json_client_execute(IntPtr client,[MarshalAs(UnmanagedType.LPUTF8Str)]string request);
    [DllImport("tdjson",CallingConvention=CallingConvention.Cdecl)]static extern void td_json_client_destroy(IntPtr client);
    readonly ConcurrentDictionary<string,TaskCompletionSource<JsonObject>> pending=new();
    readonly object gate=new();
    readonly CancellationTokenSource stop=new();
    readonly TaskCompletionSource closed=new(TaskCreationOptions.RunContinuationsAsynchronously);
    IntPtr client;Task? receiver;long sequence;bool disposing;
    public event Action<JsonObject>? Updated;
    public void Start()
    {
        lock(gate)
        {
            ObjectDisposedException.ThrowIf(disposing,this);if(receiver!=null)return;
            td_json_client_execute(IntPtr.Zero,"{\"@type\":\"setLogVerbosityLevel\",\"new_verbosity_level\":0}");
            client=td_json_client_create();if(client==IntPtr.Zero)throw new InvalidOperationException("Не удалось запустить TDLib.");
            receiver=Task.Factory.StartNew(Receive, CancellationToken.None,TaskCreationOptions.LongRunning,TaskScheduler.Default);
        }
    }
    public async Task<JsonObject> Request(JsonObject request,CancellationToken cancellation=default)
    {
        cancellation.ThrowIfCancellationRequested();string id=Interlocked.Increment(ref sequence).ToString(System.Globalization.CultureInfo.InvariantCulture);
        var completion=new TaskCompletionSource<JsonObject>(TaskCreationOptions.RunContinuationsAsynchronously);
        var copy=(JsonObject)request.DeepClone();copy["@extra"]=id;
        lock(gate)
        {
            ObjectDisposedException.ThrowIf(disposing,this);if(client==IntPtr.Zero)throw new InvalidOperationException("Telegram не подключён.");
            pending[id]=completion;
            try{td_json_client_send(client,copy.ToJsonString());}catch{pending.TryRemove(id,out _);throw;}
        }
        try{return await completion.Task.WaitAsync(TimeSpan.FromSeconds(90),cancellation).ConfigureAwait(false);}
        finally{pending.TryRemove(id,out _);}
    }
    void Receive()
    {
        try
        {
            while(!stop.IsCancellationRequested)
            {
                var pointer=td_json_client_receive(client,.1);if(pointer==IntPtr.Zero)continue;
                if(JsonNode.Parse(Marshal.PtrToStringUTF8(pointer)!) is not JsonObject node)continue;
                string id=node.Str("@extra");
                if(id!=""&&pending.TryRemove(id,out var completion))
                {
                    if(node.Type()=="error")completion.TrySetException(new TelegramException((int)node.Num("code"),node.Str("message")));
                    else completion.TrySetResult(node);
                }
                else if(node.Type().StartsWith("update",StringComparison.Ordinal))
                {
                    if(node["authorization_state"].Type()=="authorizationStateClosed")closed.TrySetResult();
                    Updated?.Invoke(node);
                }
            }
        }
        catch(Exception ex){foreach(var entry in pending.Values)entry.TrySetException(new InvalidOperationException("Соединение Telegram прервано.",ex));}
    }
    public async ValueTask DisposeAsync()
    {
        Task? loop;
        lock(gate)
        {
            if(disposing)return;disposing=true;loop=receiver;
            if(client!=IntPtr.Zero)td_json_client_send(client,"{\"@type\":\"close\"}");
        }
        if(loop!=null)
        {
            try{await closed.Task.WaitAsync(TimeSpan.FromSeconds(5)).ConfigureAwait(false);}catch(TimeoutException){}
            stop.Cancel();await loop.ConfigureAwait(false);
        }
        lock(gate){if(client!=IntPtr.Zero){td_json_client_destroy(client);client=IntPtr.Zero;}}
        foreach(var entry in pending.Values)entry.TrySetCanceled();pending.Clear();stop.Dispose();
    }
}
