using ServiceCenter.Telegram;
namespace ServiceCenter;
public sealed partial class MainWindow
{
    readonly Dictionary<string,TelegramMessage> remoteSearchSongs=new();
    async Task SearchEverywhere(string query,CancellationToken token)
    {
        var local=await Task.Run(()=>library.Search(query,token),token);token.ThrowIfCancellationRequested();local=local.Select(WithBadge).ToList();searchResults.ItemsSource=local;searchPending=false;UpdateSearchVisuals();if(local.Count>0)UiMotion.FadeIn(searchResults);
        var session=telegram;if(session?.Ready!=true||state.TelegramSongChats.Count==0){status.Text=T("Найдено в папках: ","Знайдено в папках: ")+local.Count;return;}
        await Task.Delay(350,token);
        var found=await TelegramSongs.QuickFind(session,query,state.TelegramSongChats.ToArray(),token);token.ThrowIfCancellationRequested();
        if(!ReferenceEquals(session,telegram))return;
        var remote=new List<Song>();foreach(var result in found.Candidates){var message=result.Message!;string key=$"tg:{message.ChatId}:{message.Id}";remoteSearchSongs[key]=message;remote.Add(new Song(key,System.IO.Path.GetFileNameWithoutExtension(result.Name)+" · Telegram","","",false,false,result.Score));}
        searchResults.ItemsSource=remote.Concat(local).ToArray();UpdateSearchVisuals();if(local.Count==0)UiMotion.FadeIn(searchResults);TouchSearch();status.Text=T("Telegram: ","Telegram: ")+remote.Count+T(" · папки: "," · папки: ")+local.Count+(found.Limited?T(" · показаны первые совпадения"," · показано перші збіги"):"")+(found.Errors.Count>0?T(" · часть каналов недоступна"," · частина каналів недоступна"):"");
    }
    async Task<string?> ResolveSong(string path)
    {
        if(!remoteSearchSongs.TryGetValue(path,out var message))return path.StartsWith("tg:",StringComparison.Ordinal)?null:path;
        var session=telegram;if(session==null)return null;
        var file=await session.ImportPresentation(message,telegramLifetime.Token);
        LocalTelegramFile(file);return file;
    }
}
