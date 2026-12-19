namespace ServiceCenter.Telegram;

public sealed record SongMatchGroup(string Title,IReadOnlyList<SongCandidate> Variants);
public static partial class TelegramSongs
{
    // Presentation only: keep the existing search scope, matching and Telegram-first priority.
    public static IReadOnlyList<SongMatchGroup> Group(IEnumerable<string> titles,IEnumerable<SongCandidate> candidates)
    {
        var rows=candidates.ToLookup(c=>Normalize(c.Title));
        return titles.DistinctBy(Normalize).Select(title=>new SongMatchGroup(title,rows[Normalize(title)]
            .OrderBy(c=>c.Message==null?1:0).ThenByDescending(c=>c.Score)
            .DistinctBy(c=>c.Message is { } message?$"tg:{message.ChatId}:{message.Id}":"file:"+c.Path?.ToUpperInvariant()).ToArray())).ToArray();
    }
}
