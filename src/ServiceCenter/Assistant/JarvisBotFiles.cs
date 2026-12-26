// SPDX-License-Identifier: GPL-3.0-only
using System.IO;
using System.Net.Http;
using System.Text.RegularExpressions;

namespace ServiceCenter.Assistant;

internal sealed partial class JarvisBotApi
{
    internal const long IncomingLimit=20*1024*1024;
    internal async Task Download(string file,string destination,CancellationToken ct)
    {
        var data=await Call("getFile",new{file_id=file},ct);
        string? path=data.GetProperty("file_path").GetString();
        if(path==null||!Regex.IsMatch(path,@"\A[a-zA-Z0-9_-]+/[a-zA-Z0-9_-]+\.[a-zA-Z0-9]{1,8}\z"))throw new BotFailure();
        try
        {
            using var response=await http.GetAsync(endpoint.Replace(".org/bot",".org/file/bot")+path,HttpCompletionOption.ResponseHeadersRead,ct);
            if(!response.IsSuccessStatusCode||response.Content.Headers.ContentLength>IncomingLimit)throw new BotFailure();
            await using var source=await response.Content.ReadAsStreamAsync(ct);
            await using var output=new FileStream(destination,FileMode.CreateNew,FileAccess.Write,FileShare.None,65536,true);
            var buffer=new byte[65536];
            int count;
            while((count=await source.ReadAsync(buffer,ct))>0)
            {
                if(output.Position+count>IncomingLimit)throw new BotFailure();
                await output.WriteAsync(buffer.AsMemory(0,count),ct);
            }
            if(output.Position==0)throw new BotFailure();
        }
        catch(Exception)when(!ct.IsCancellationRequested){throw new BotFailure();}
    }
    internal async Task SendFile(long id,string path,CancellationToken ct)
    {
        await using var input=new FileStream(path,FileMode.Open,FileAccess.Read,FileShare.Read,65536,true);
        if(input.Length is <=0 or >49*1024*1024)throw new BotFailure();
        using var form=new MultipartFormDataContent();
        form.Add(new StringContent(id.ToString(System.Globalization.CultureInfo.InvariantCulture)),"chat_id");
        form.Add(new StringContent("true"),"disable_notification");
        form.Add(new StreamContent(input),"document",Path.GetFileName(path));
        await Post("sendDocument",form,ct);
    }
}
