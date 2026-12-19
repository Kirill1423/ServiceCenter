// SPDX-License-Identifier: GPL-3.0-only
using System.Diagnostics;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Text.Json;
using System.Text.RegularExpressions;
namespace ServiceCenter;

public sealed partial class MainWindow
{
    static readonly HttpClient referenceSearch=new(new HttpClientHandler{AllowAutoRedirect=false,UseCookies=false})
        {Timeout=TimeSpan.FromSeconds(12),MaxResponseContentBufferSize=512_000};
    internal sealed record ReferenceHit(string Title,string Snippet,string Url);
    internal static async Task<List<ReferenceHit>> SearchReferences(string query,bool uk,CancellationToken token,HttpClient? client=null)
    {
        if(query.Length is 0 or >240)throw new InvalidDataException("1–240");
        var wikipedia=uk?"https://uk.wikipedia.org":"https://ru.wikipedia.org";
        using var request=new HttpRequestMessage(HttpMethod.Get,wikipedia+"/w/api.php?action=query&list=search&format=json&utf8=1&srlimit=4&srsearch="+Uri.EscapeDataString(query));
        request.Headers.UserAgent.ParseAdd("ServiceCenter/0.30.0 (interactive reference lookup; Windows)");
        using var response=await (client??referenceSearch).SendAsync(request,token);
        response.EnsureSuccessStatusCode();
        using var json=JsonDocument.Parse(await response.Content.ReadAsByteArrayAsync(token));
        var hits=new List<ReferenceHit>();
        if(!json.RootElement.TryGetProperty("query",out var data)||!data.TryGetProperty("search",out var rows))return hits;
        foreach(var item in rows.EnumerateArray().Take(4))
        {
            if(!item.TryGetProperty("pageid",out var page)||!page.TryGetInt64(out long id)||id<=0)continue;
            string title=item.GetProperty("title").GetString()??"";
            string snippet=WebUtility.HtmlDecode(Regex.Replace(item.GetProperty("snippet").GetString()??"","<[^>]*>","",RegexOptions.None,TimeSpan.FromMilliseconds(80)));
            hits.Add(new(title[..Math.Min(150,title.Length)],snippet[..Math.Min(400,snippet.Length)],wikipedia+"/?curid="+id));
        }
        return hits;
    }
    async Task SearchInternet(string query,CancellationToken token)
    {
        if(query.Length is 0 or >240){Bubble(T("Уточните запрос до 240 символов.","Уточніть запит до 240 символів."));return;}
        var card=Bubble(T("Поиск в Википедии · ","Пошук у Вікіпедії · ")+query);
        void Open(string url)
        {
            try{Process.Start(new ProcessStartInfo(url){UseShellExecute=true});}
            catch(Exception e){Bubble(e.Message,save:false);}
        }
        card.Children.Add(Button(T("Искать в Google в браузере","Шукати в Google у браузері"),()=>Open("https://www.google.com/search?q="+Uri.EscapeDataString(query))));
        try
        {
            var hits=await SearchReferences(query,state.Language=="uk",token);
            token.ThrowIfCancellationRequested();
            if(hits.Count==0)Bubble(T("Совпадений нет.","Збігів немає."));
            foreach(var item in hits)
                Bubble(item.Title+"\n"+item.Snippet+"\n"+item.Url).Children.Add(Button(T("Открыть источник","Відкрити джерело"),()=>Open(item.Url)));
        }
        catch(Exception ex) when(!token.IsCancellationRequested&&ex is HttpRequestException or JsonException or TaskCanceledException or InvalidOperationException or KeyNotFoundException)
        {Bubble(T("Википедия недоступна. Можно повторить запрос или открыть поиск в браузере.","Вікіпедія недоступна. Можна повторити запит або відкрити пошук у браузері."));}
    }
}
