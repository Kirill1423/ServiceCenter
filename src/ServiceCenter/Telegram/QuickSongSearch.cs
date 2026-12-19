using System.IO;
namespace ServiceCenter.Telegram;
public static partial class TelegramSongs
{
    // Query only selected chats, without walking their complete attachment histories on every keystroke.
    public static async Task<SongSearchResult> QuickFind(TelegramSession session,string query,IEnumerable<long> selected,CancellationToken token)
    {
        var chats=selected.Distinct().Where(id=>session.Chats.TryGetValue(id,out var chat)&&chat.SongScope).ToArray();
        using var slots=new SemaphoreSlim(3);var groups=await Task.WhenAll(chats.Select(async id=>
        {
            await slots.WaitAsync(token).ConfigureAwait(false);try{var result=await session.Search(id,query,documents:true,cancellation:token).ConfigureAwait(false);return new SongSearchResult(result.Messages.Where(m=>m.Presentation&&!m.Secret).Select(m=>new SongCandidate(query,session.Chats.GetValueOrDefault(id)?.Title??"Telegram",m.Name,null,m,Match(query,m.Name))).ToArray(),result.Next!=0,Array.Empty<string>());}catch(TelegramException error){return new SongSearchResult(Array.Empty<SongCandidate>(),false,new[]{error.Message});}finally{slots.Release();}
        }));
        return new(groups.SelectMany(g=>g.Candidates).OrderByDescending(c=>c.Score).DistinctBy(c=>Normalize(Path.GetFileNameWithoutExtension(c.Name))).ToArray(),groups.Any(g=>g.Limited),groups.SelectMany(g=>g.Errors).ToArray());
    }
}
