// SPDX-License-Identifier: GPL-3.0-only
using System.IO;
using System.Net.Http;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace ServiceCenter.Assistant;

// Telegram requires the token in the path. Never surface transport errors, response bodies or URLs.
internal sealed class BotFailure(int status=0,int delay=0):Exception("Telegram Bot API")
{
    internal int Status=>status;
    internal int Delay=>Math.Clamp(delay,0,3600);
    internal bool Fatal=>Status is 401 or 404 or 409;
}

internal sealed partial class JarvisBotApi
{
    static readonly HttpClient transport=new(new HttpClientHandler{AllowAutoRedirect=false,UseCookies=false})
        {Timeout=TimeSpan.FromSeconds(35),MaxResponseContentBufferSize=4*1024*1024};
    readonly HttpClient http;
    readonly string endpoint;
    internal JarvisBotApi(string token,HttpClient? test=null)
    {
        if(!Regex.IsMatch(token,@"\A[1-9]\d{4,18}:[a-zA-Z0-9_-]{24,128}\z",RegexOptions.ECMAScript))
            throw new BotFailure(401);
        endpoint="https://api.telegram.org/bot"+token+"/";
        http=test??transport;
    }
    async Task<JsonElement> Post(string method,HttpContent body,CancellationToken ct)
    {
        using(body)
        try
        {
            ct.ThrowIfCancellationRequested();
            using var response=await http.PostAsync(endpoint+method,body,ct);
            ct.ThrowIfCancellationRequested();
            var json=await response.Content.ReadFromJsonAsync<JsonElement>(ct);
            if(!response.IsSuccessStatusCode||!json.GetProperty("ok").GetBoolean())
            {
                int delay=0;
                if(json.TryGetProperty("parameters",out var p)&&p.TryGetProperty("retry_after",out var t))t.TryGetInt32(out delay);
                throw new BotFailure((int)response.StatusCode,delay);
            }
            return json.GetProperty("result");
        }
        catch(OperationCanceledException)when(ct.IsCancellationRequested){throw new OperationCanceledException(ct);}
        catch(BotFailure){throw;}
        catch{throw new BotFailure();}
    }
    Task<JsonElement> Call(string method,object data,CancellationToken ct)=>Post(method,JsonContent.Create(data),ct);
    internal async Task<(long Id,string Name)> Identity(CancellationToken ct)
    {
        var me=await Call("getMe",new{},ct);
        if(!me.GetProperty("is_bot").GetBoolean()||me.GetProperty("id").GetInt64() is not >0||
            me.GetProperty("username").GetString() is not {} name||!Regex.IsMatch(name,@"\A[A-Za-z0-9_]{5,32}\z"))throw new BotFailure();
        var hook=await Call("getWebhookInfo",new{},ct);
        if(!string.IsNullOrEmpty(hook.GetProperty("url").GetString()))throw new BotFailure(409);
        return (me.GetProperty("id").GetInt64(),name);
    }
    internal Task<JsonElement> Poll(long offset,CancellationToken ct)=>Call("getUpdates",
        new{offset,limit=offset<0?1:25,timeout=offset<0?0:20,allowed_updates=new[]{"message","callback_query"}},ct);
    internal Task Send(long id,string text,CancellationToken ct,object? buttons=null)
    {
        if(text.Length>4000)text=text[..(char.IsHighSurrogate(text[3999])?3999:4000)]+"…";
        return Call("sendMessage",new{chat_id=id,text,disable_notification=true,
            link_preview_options=new{is_disabled=true},reply_markup=buttons},ct);
    }
    internal Task Acknowledge(string id,string text,CancellationToken ct)=>
        Call("answerCallbackQuery",new{callback_query_id=id,text},ct);
    internal async Task SendOutput(long id,string caption,byte[] jpg,CancellationToken ct)
    {
        using var form=new MultipartFormDataContent();
        form.Add(new StringContent(id.ToString(System.Globalization.CultureInfo.InvariantCulture)),"chat_id");
        form.Add(new StringContent(caption),"caption");
        form.Add(new StringContent("true"),"disable_notification");
        form.Add(new ByteArrayContent(jpg),"photo","output.jpg");
        await Post("sendPhoto",form,ct);
    }
    internal async Task SetAvatar(byte[] jpg,CancellationToken ct)
    {
        var form=new MultipartFormDataContent();
        form.Add(new StringContent("""{"type":"static","photo":"attach://portrait"}"""),"photo");
        var part=new ByteArrayContent(jpg);
        part.Headers.ContentType=new("image/jpeg");
        form.Add(part,"portrait","jarvis.jpg");
        await Post("setMyProfilePhoto",form,ct);
    }
    internal async Task<string?> Photo(long user,CancellationToken ct)
    {
        var json=await Call("getUserProfilePhotos",new{user_id=user,limit=1},ct);
        var photos=json.GetProperty("photos");
        if(photos.GetArrayLength()==0||photos[0].GetArrayLength()==0)return null;
        return photos[0][0].GetProperty("file_id").GetString();
    }
    internal async Task<byte[]> Preview(string file,CancellationToken ct)
    {
        var result=await Call("getFile",new{file_id=file},ct);
        var path=result.GetProperty("file_path").GetString();
        if(path==null||!Regex.IsMatch(path,@"\Aphotos/[a-zA-Z0-9_-]+\.jpg\z"))throw new BotFailure();
        try{return await http.GetByteArrayAsync(endpoint.Replace(".org/bot",".org/file/bot")+path,ct);}
        catch{throw new BotFailure();}
    }
}
