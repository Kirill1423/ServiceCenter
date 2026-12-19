namespace ServiceCenter;

public static class SongQueues
{
    static SavedSongQueue Snapshot(AppState state,string name,Guid id)=>new()
    {
        Id=id,Name=name,Songs=state.SongQueue.ToList(),
        Tracks=state.SongTracks.Where(pair=>state.SongQueue.Contains(pair.Key,StringComparer.OrdinalIgnoreCase)).ToDictionary(pair=>pair.Key,pair=>pair.Value,StringComparer.OrdinalIgnoreCase)
    };
    static string ValidName(AppState state,string name,Guid? except=null)
    {
        name=name.Trim();if(name.Length is <1 or >100)throw new ArgumentException("Название должно содержать от 1 до 100 символов. / Назва має містити від 1 до 100 символів.");
        if(state.SavedQueues.Any(q=>q.Id!=except&&string.Equals(q.Name,name,StringComparison.OrdinalIgnoreCase)))throw new ArgumentException("Список с таким названием уже есть. / Список із такою назвою вже є.");
        return name;
    }
    public static SavedSongQueue SaveAs(AppState state,string name)
    {
        var queue=Snapshot(state,ValidName(state,name),Guid.NewGuid());state.SavedQueues.Add(queue);state.SavedQueueId=queue.Id;return queue;
    }
    public static void Update(AppState state,Guid id)
    {
        int index=state.SavedQueues.FindIndex(q=>q.Id==id);if(index<0)throw new InvalidOperationException("Список не найден. / Список не знайдено.");
        state.SavedQueues[index]=Snapshot(state,state.SavedQueues[index].Name,id);
    }
    public static void Rename(AppState state,Guid id,string name)
    {var queue=state.SavedQueues.Single(q=>q.Id==id);queue.Name=ValidName(state,name,id);}
    public static void Load(AppState state,Guid id)
    {
        var queue=state.SavedQueues.Single(q=>q.Id==id);state.SongQueue=queue.Songs.ToList();
        foreach(string path in queue.Songs.Distinct(StringComparer.OrdinalIgnoreCase))
        {state.SongTracks.Remove(path);if(queue.Tracks.TryGetValue(path,out var track))state.SongTracks[path]=track;}
        state.SavedQueueId=id;
    }
    public static void Delete(AppState state,Guid id)
    {state.SavedQueues.RemoveAll(q=>q.Id==id);if(state.SavedQueueId==id)state.SavedQueueId=null;}
    public static bool Changed(AppState state)
    {
        var saved=state.SavedQueues.FirstOrDefault(q=>q.Id==state.SavedQueueId);if(saved==null)return false;
        var current=Snapshot(state,saved.Name,saved.Id);
        return !saved.Songs.SequenceEqual(current.Songs,StringComparer.OrdinalIgnoreCase)||saved.Tracks.Count!=current.Tracks.Count||saved.Tracks.Any(pair=>!current.Tracks.TryGetValue(pair.Key,out var track)||!string.Equals(track,pair.Value,pair.Value.StartsWith("https://",StringComparison.OrdinalIgnoreCase)?StringComparison.Ordinal:StringComparison.OrdinalIgnoreCase));
    }
}
