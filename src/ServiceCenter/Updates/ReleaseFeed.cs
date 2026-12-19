// SPDX-License-Identifier: GPL-3.0-only
using System.Diagnostics;
using System.IO;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text.Json;
namespace ServiceCenter.Updates;

internal sealed record ReleaseItem(ReleaseTicket Ticket,string Packet);
internal sealed record TransferStatus(long Done,long Total,double Speed)
{
    internal TimeSpan? Remaining=>Speed>0?TimeSpan.FromSeconds(Math.Min(864000,(Total-Done)/Speed)):null;
}
internal sealed class ReleaseFeed(HttpClient? client=null,string publicKey=ReleaseIdentity.PublicKey)
{
    static readonly HttpClient network=new(new HttpClientHandler{AllowAutoRedirect=false,UseCookies=false})
        {Timeout=Timeout.InfiniteTimeSpan};
    internal const string Marker="<!-- ServiceCenter-v1 ";
    internal static List<ReleaseItem> Parse(Stream stream,string publicKey=ReleaseIdentity.PublicKey)
    {
        using var json=JsonDocument.Parse(stream,new JsonDocumentOptions{MaxDepth=32});
        var found=new List<ReleaseItem>();
        foreach(var entry in json.RootElement.EnumerateArray())
        {
            if(entry.GetProperty("draft").GetBoolean())continue;
            string body=entry.GetProperty("body").GetString()??"";
            int start=body.LastIndexOf(Marker,StringComparison.Ordinal);
            if(start<0)continue;
            start+=Marker.Length;
            int end=body.IndexOf(" -->",start,StringComparison.Ordinal);
            if(end<start)throw new InvalidDataException();
            string packet=body[start..end];
            var release=ReleaseTicket.Read(packet,publicKey);
            if(entry.GetProperty("tag_name").GetString()!=release.Tag||entry.GetProperty("prerelease").GetBoolean()!=release.Preview||
                !entry.GetProperty("assets").EnumerateArray().Any(a=>
                    a.GetProperty("name").GetString()==release.FileName&&a.GetProperty("size").GetInt64()==release.Size&&
                    release.Url.AbsoluteUri.Equals(a.GetProperty("browser_download_url").GetString(),StringComparison.OrdinalIgnoreCase)))
                throw new InvalidDataException("Release does not match manifest");
            found.Add(new(release,packet));
        }
        return found.OrderByDescending(i=>i.Ticket.Version).ToList();
    }
    internal static (ReleaseItem? Upgrade,ReleaseItem? Previous) Choose(IEnumerable<ReleaseItem> source,Version installed,bool preview)
    {
        var eligible=source.Where(i=>preview||!i.Ticket.Preview).OrderByDescending(i=>i.Ticket.Version).ToArray();
        return (eligible.FirstOrDefault(i=>i.Ticket.Version>installed),eligible.FirstOrDefault(i=>i.Ticket.Version<installed));
    }
    static bool Trusted(Uri uri)=>uri.Scheme==Uri.UriSchemeHttps&&uri.IsDefaultPort&&uri.UserInfo==""&&
        uri.Host is "github.com" or "api.github.com" or "release-assets.githubusercontent.com" or "objects.githubusercontent.com";
    async Task<HttpResponseMessage> Open(Uri address,CancellationToken token)
    {
        for(int n=0;n<5;n++)
        {
            if(!Trusted(address))throw new InvalidDataException();
            using var request=new HttpRequestMessage(HttpMethod.Get,address);
            request.Headers.UserAgent.ParseAdd("ServiceCenter/"+BuildInfo.Version);
            using var connect=CancellationTokenSource.CreateLinkedTokenSource(token);
            connect.CancelAfter(TimeSpan.FromSeconds(25));
            var response=await (client??network).SendAsync(request,HttpCompletionOption.ResponseHeadersRead,connect.Token);
            if(response.StatusCode==System.Net.HttpStatusCode.OK)return response;
            using(response)
            {
                if((int)response.StatusCode is >=300 and <400&&response.Headers.Location is {} redirect)
                    address=new Uri(address,redirect);
                else throw new HttpRequestException("GitHub HTTP "+(int)response.StatusCode,null,response.StatusCode);
            }
        }
        throw new InvalidDataException();
    }
    internal async Task<List<ReleaseItem>> Check(CancellationToken token)
    {
        using var limit=CancellationTokenSource.CreateLinkedTokenSource(token);
        limit.CancelAfter(TimeSpan.FromSeconds(28));
        using var response=await Open(new($"https://api.github.com/repos/{ReleaseIdentity.Repository}/releases?per_page=50"),limit.Token);
        await response.Content.LoadIntoBufferAsync(6_000_000,limit.Token);
        using var stream=await response.Content.ReadAsStreamAsync(limit.Token);
        return Parse(stream,publicKey);
    }
    internal async Task<string> Download(ReleaseItem item,string folder,IProgress<TransferStatus> progress,CancellationToken token)
    {
        var release=ReleaseTicket.Read(item.Packet,publicKey);
        if(release!=item.Ticket)throw new InvalidDataException();
        Directory.CreateDirectory(folder);
        string path=Path.Combine(folder,release.FileName);
        using var response=await Open(release.Url,token);
        if(response.Content.Headers.ContentLength is long length&&length!=release.Size)throw new InvalidDataException();
        await using var input=await response.Content.ReadAsStreamAsync(token);
        string temp=path+"."+Guid.NewGuid().ToString("N")+".part";
        try
        {
            await using(var output=new FileStream(temp,FileMode.CreateNew,FileAccess.ReadWrite,FileShare.None,131072,true))
            {
                var data=new byte[131072];long total=0,last=0;var watch=Stopwatch.StartNew();
                using var stall=CancellationTokenSource.CreateLinkedTokenSource(token);
                while(true)
                {
                    stall.CancelAfter(TimeSpan.FromSeconds(45));
                    int count=await input.ReadAsync(data,stall.Token);
                    if(count==0)break;
                    if((total+=count)>release.Size)throw new InvalidDataException();
                    await output.WriteAsync(data.AsMemory(0,count),token);
                    if(watch.ElapsedMilliseconds-last>=300||total==release.Size)
                    {
                        last=watch.ElapsedMilliseconds;
                        progress.Report(new(total,release.Size,total/Math.Max(0.01,watch.Elapsed.TotalSeconds)));
                    }
                }
                output.Position=0;
                await release.Verify(output,token);
            }
            token.ThrowIfCancellationRequested();
            File.Move(temp,path);
            return path;
        }
        finally{if(File.Exists(temp))File.Delete(temp);}
    }
}
