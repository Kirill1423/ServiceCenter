// SPDX-License-Identifier: GPL-3.0-only
using System.Collections.Concurrent;
using System.IO;

namespace ServiceCenter;

internal enum PreparationState { Waiting, Working, Ready, Failed }
internal sealed record PreparationPlan(string? Active,string? ActiveKey,string[] Queue,string[] Service,
    string[] Telegram,string[] Frequent,string[] Library,long Limit,bool Background)
{
    public IEnumerable<(string Path,int Rank)> Ordered()
    {
        var seen=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        int i=Array.FindIndex(Queue,s=>string.Equals(s,Active,StringComparison.OrdinalIgnoreCase));
        string[] first=[Active??"",i+1<Queue.Length?Queue[i+1]:""];
        string[][] tiers=[first,Queue,Service,Telegram,Frequent,Library];
        for(int rank=0;rank<tiers.Length;rank++)
        {
            if(!Background&&rank>=3)break;
            foreach(var path in tiers[rank])
                if(!string.IsNullOrWhiteSpace(path)&&LibraryService.Supported(path)&&seen.Add(path))
                    yield return (path,rank);
        }
    }
}

// One consumer. Replacing the plan changes priorities without dropping queue entries.
internal sealed class PreparationWorker(CacheStorage cache,Action<string,PreparationState> report,Action<long,int> usage)
{
    readonly record struct Stamp(long Size,long Ticks)
    {
        public static Stamp Read(string path)
        {
            try{var file=new FileInfo(path);if(file.Exists)return new(file.Length,file.LastWriteTimeUtc.Ticks);}
            catch(Exception ex)when(ex is IOException or UnauthorizedAccessException or ArgumentException){}
            return new(-1,0);
        }
    }
    sealed record Known(Stamp Stamp,string? Key,PreparationState State);
    readonly HashSet<string> deferred=new(StringComparer.OrdinalIgnoreCase);
    readonly Dictionary<string,Known> known=new(StringComparer.OrdinalIgnoreCase);
    readonly SemaphoreSlim pulse=new(0,1);
    readonly ConcurrentQueue<(string Path,string? Key,bool Force)> updates=new();
    volatile PreparationPlan? latest;
    volatile bool foreground,paused;
    public void Pause(bool value){paused=value;Wake();}
    int clear;
    public void Update(PreparationPlan plan){latest=plan;Wake();}
    public void Changed(string path){updates.Enqueue((path,null,true));Wake();}
    public void Opened(string path,string? key){updates.Enqueue((path,key,false));Wake();}
    public void Foreground(bool busy){foreground=busy;Wake();}
    public void Clear(){Interlocked.Exchange(ref clear,1);Wake();}
    void Wake(){try{pulse.Release();}catch(SemaphoreFullException){}}

    void Set(string path,Stamp stamp,string? key,PreparationState state)
    {
        var current=new Known(stamp,key,state);
        if(state!=PreparationState.Waiting)deferred.Remove(path);
        if(known.GetValueOrDefault(path)==current)return;
        known[path]=current;
        report(path,state);
    }
    void Trim(PreparationPlan plan,bool reset=false,bool age=false)
    {
        var priority=plan.Queue.Concat(plan.Service).Select(p=>known.GetValueOrDefault(p)?.Key).OfType<string>().ToHashSet();
        var removed=cache.Trim(plan.Limit,plan.ActiveKey,reset,age,priority).ToHashSet();
        if(removed.Count>0)
            foreach(var item in known.Where(e=>e.Value.Key!=null&&removed.Contains(e.Value.Key)).ToArray())
            {
                Set(item.Key,item.Value.Stamp,null,PreparationState.Waiting);
                if(!reset)deferred.Add(item.Key);
            }
        usage(cache.Bytes,cache.Count);
    }

    async Task<bool> IsCached(string path,CancellationToken token)
    {
        try
        {
            var hash=await PresentationLoader.DigestAsync(path,token);
            return cache.Contains(PresentationLoader.CacheKey(hash,path.EndsWith(".pdf",StringComparison.OrdinalIgnoreCase)?null:ImportService.ConverterPath()));
        }
        catch(Exception e)when(e is IOException or UnauthorizedAccessException){return false;}
    }
    public async Task Run(CancellationToken token)
    {
        // Do not block the first foreground open on a scan of the existing cache.
        if(ImportService.ConverterPath() is {} converter)
        {
            try{await PresentationLoader.WarmAsync(converter,token);}
            catch(Exception ex)when(ex is IOException or System.ComponentModel.Win32Exception){}
        }
        cache.Scan(token);
        var checkedAt=DateTime.MinValue;
        PreparationPlan? plan=null;
        var todo=new Queue<(string Path,int Rank)>();
        long nextPoll=0;
        bool cleared=false;
        while(true)
        {
            token.ThrowIfCancellationRequested();
            var requested=latest;
            if(requested==null||foreground||paused){await pulse.WaitAsync(token);continue;}
            bool rebuild=!ReferenceEquals(requested,plan);
            if(rebuild&&plan!=null&&(!requested.Queue.SequenceEqual(plan.Queue)||!requested.Service.SequenceEqual(plan.Service)||plan.Active!=requested.Active))
                deferred.Clear();
            if(rebuild&&plan!=null&&(requested.Limit!=plan.Limit||requested.Background!=plan.Background))
            {
                deferred.Clear();cleared=false;
                foreach(var item in known.Where(e=>e.Value.State==PreparationState.Waiting).ToArray())known.Remove(item.Key);
            }
            plan=requested;
            bool reset=Interlocked.Exchange(ref clear,0)==1;
            if(reset){cleared=true;deferred.Clear();cache.Scan(token);rebuild=true;}
            var forced=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            while(updates.TryDequeue(out var update))
            {
                if(update.Force){known.Remove(update.Path);forced.Add(update.Path);continue;}
                var stamp=Stamp.Read(update.Path);
                if(update.Key!=null)cache.Observe(update.Key);
                Set(update.Path,stamp,update.Key,update.Key==null?PreparationState.Failed:PreparationState.Ready);
            }
            bool age=DateTime.UtcNow-checkedAt>TimeSpan.FromDays(1);
            if(rebuild||reset||age||cache.Bytes>plan.Limit)
            {
                Trim(plan,reset,age);
                if(age)checkedAt=DateTime.UtcNow;
            }
            if(rebuild)
            {
                todo=new(plan.Ordered());
                nextPoll=Environment.TickCount64+4000;
            }
            if(forced.Count>0||Environment.TickCount64>=nextPoll)
            {
                var check=forced.Select(p=>(Path:p,Rank:1))
                    .Concat(plan.Ordered().TakeWhile(item=>item.Rank<=2));
                todo=new(check.Concat(todo).DistinctBy(item=>item.Path,StringComparer.OrdinalIgnoreCase));
                nextPoll=Environment.TickCount64+4000;
            }
            if(!todo.TryDequeue(out var entry))
            {
                if(known.Count>0)usage(cache.Bytes,cache.Count);
                await pulse.WaitAsync(4000,token);
                continue;
            }
            var (path,rank)=entry;
            if(cleared&&rank>2)continue;
            var stampNow=Stamp.Read(path);
            if(known.TryGetValue(path,out var previous)&&previous.Stamp==stampNow)
            {
                if(previous.Key!=null&&File.Exists(Path.Combine(cache.DirectoryPath,previous.Key,SlideArchive.FileName)))continue;
                if(previous.State==PreparationState.Failed||previous.State==PreparationState.Waiting&&(rank>2||deferred.Contains(path)))continue;
            }
            if(stampNow.Size<0){Set(path,stampNow,null,PreparationState.Failed);continue;}
            // Leave room for the operator's queue, and never churn through an oversized library.
            if(rank>=3&&cache.Bytes>=plan.Limit*95/100&&!await IsCached(path,token))
            {
                Set(path,stampNow,null,PreparationState.Waiting);continue;
            }
            Set(path,stampNow,null,PreparationState.Working);
            bool cached=false;
            try
            {
                var key=await PresentationLoader.PrepareAsync(path,cache.DirectoryPath,token);
                cached=cache.Contains(key);cache.Observe(key);
                Set(path,stampNow,key,PreparationState.Ready);
                Trim(latest??plan);
            }
            catch(OperationCanceledException)when(token.IsCancellationRequested){throw;}
            catch(Exception){Set(path,stampNow,null,PreparationState.Failed);}
            // Give foreground work the gate between songs. Library scans run at a lower duty cycle.
            await pulse.WaitAsync(cached?5:rank>=3?850:40,token);
        }
    }
}
