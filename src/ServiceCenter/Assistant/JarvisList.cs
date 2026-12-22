// SPDX-License-Identifier: GPL-3.0-only
using System.IO;
using System.Windows;
using System.Windows.Controls;
using ServiceCenter.Telegram;

namespace ServiceCenter;

public sealed partial class MainWindow
{
    // Live selections belong to this operator. The shared journal only stores the text of the reply.
    readonly SemaphoreSlim jarvisListScan=new(1,1);
    internal static (int Exact,int Review,string[] Missing) ListTotals(IReadOnlyList<SongMatchGroup> groups)
    {
        var missing=groups.Where(g=>g.Variants.Count==0).Select(g=>g.Title).ToArray();
        int exact=groups.Count(g=>g.Variants.Count==1&&g.Variants[0].Score==1);
        return (exact,groups.Count-exact-missing.Length,missing);
    }
    async Task ReviewJarvisList(StackPanel? card,IReadOnlyList<string> titles,CancellationToken token,Action<string>? summary=null)
    {
        var report=Text(T("Проверяю названия…","Перевіряю назви…"),true);
        report.Tag="ListReport";card?.Children.Add(report);
        var session=telegram;
        var scope=state.TelegramSongChats.Distinct().ToArray();
        var queued=state.SongQueue.ToArray();
        long epoch=journalSession;
        bool online=session?.Ready==true&&scope.Length>0;
        bool Current()=>!closingWindow&&epoch==journalSession&&(card==null||card.Parent is Border b&&chatLog.Children.Contains(b));
        bool SameScope()=>session==telegram&&session?.Ready==true&&scope.ToHashSet().SetEquals(state.TelegramSongChats);
        var stale=T("Чаты изменились. Повторите поиск.","Чати змінилися. Повторіть пошук.");
        try
        {
            await jarvisListScan.WaitAsync(token);
            SongSearchResult found;
            string warning="";
            try
            {
                if(!Current())return;
                if(online&&!SameScope()){report.Text=stale;return;}
                using var linked=CancellationTokenSource.CreateLinkedTokenSource(token,telegramLifetime.Token);
                var ct=online?linked.Token:token;
                if(online&&unigramWire!=null)
                {
                    try{await unigramWire.EnsureGroups(ct);}
                    catch(Exception e)when(e is not OperationCanceledException){online=false;warning=T("Список чатов недоступен.","Список чатів недоступний.");}
                }
                if(online&&!SameScope()){report.Text=stale;return;}
                if(online&&scope.Any(id=>!session!.Chats.TryGetValue(id,out var chat)||!chat.SongScope))
                    warning=T("Часть выбранных чатов недоступна.","Частина вибраних чатів недоступна.");
                report.Text=online?T("Проверяю выбранные чаты и библиотеку…","Перевіряю вибрані чати й бібліотеку…"):
                    T("Проверяю библиотеку…","Перевіряю бібліотеку…");
                found=await Task.Run(async ()=>{
                    IEnumerable<Song> Local(string title)=>library.Search(title,ct)
                        .Where(s=>!s.Deleted&&!s.Missing&&File.Exists(s.Path));
                    var matches=online?await TelegramSongs.Find(session!,titles,scope,Local,ct):
                        new SongSearchResult(titles.SelectMany(title=>Local(title).Select(s=>
                            new SongCandidate(title,"",s.Title,s.Path,null,TelegramSongs.Match(title,s.Path)))).ToArray(),false,[]);
                    var rows=matches.Candidates.ToList();
                    foreach(var title in titles)
                    {
                        ct.ThrowIfCancellationRequested();
                        foreach(var path in queued)
                        {
                            double score=TelegramSongs.Match(title,path);
                            if(score>=.6&&File.Exists(path))rows.Add(new(title,"",Path.GetFileName(path),path,null,score));
                        }
                    }
                    return matches with{Candidates=rows};
                },ct);
                ct.ThrowIfCancellationRequested();
            }
            finally{jarvisListScan.Release();}
            if(!Current())return;
            if(online&&!SameScope()){report.Text=stale;return;}
            var groups=TelegramSongs.Group(titles,found.Candidates);
            var totals=ListTotals(groups);
            var lines=new List<string>{
                T("Точных совпадений","Точних збігів")+" · "+totals.Exact,
                T("Проверить вручную","Перевірити вручну")+" · "+totals.Review,
                T("Не найдено","Не знайдено")+" · "+totals.Missing.Length};
            if(totals.Missing.Length>0)lines.Add(string.Join("\n",totals.Missing.Select(x=>"– "+x)));
            if(!online)lines.Add(T("Только библиотека и очередь. Для поиска в Telegram нужны вход и выбор чатов.",
                "Лише бібліотека й черга. Для пошуку в Telegram потрібні вхід і вибір чатів."));
            if(warning!="")lines.Add(warning);
            if(found.Errors.Count>0||found.Limited)lines.Add(T("Поиск в Telegram неполный.","Пошук у Telegram неповний."));
            report.Text=string.Join("\n",lines);
            if(card==null||totals.Exact+totals.Review==0)return;
            var body=new StackPanel();
            var rows=SongMatchCards(titles,found,body);
            var expand=new Expander{Header=T("Выбрать песни","Вибрати пісні"),Content=body,Tag="JarvisList"};
            card.Children.Add(expand);
            var mark=Button(T("Отметить точные","Позначити точні"),()=>{
                for(int i=0;i<rows.Count;i++)
                    rows[i].Check.IsChecked=groups[i].Variants.Count==1&&groups[i].Variants[0].Score==1;
            });
            mark.Tag="ListExact";body.Children.Insert(0,mark);
            var outcome=Text("",true);outcome.Tag="ListOutcome";
            var apply=Button(T("В очередь · отмеченные","У чергу · позначені"),()=>AssistantAction(async cancel=>{
                var selected=rows.Where(r=>r.Check.IsChecked==true&&r.Candidate!=null).Select(r=>r.Candidate!).ToArray();
                if(selected.Length==0){outcome.Text=T("Отметьте песни.","Позначте пісні.");return;}
                body.IsEnabled=false;
                int added=0,already=0;
                var used=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                try
                {
                    foreach(var item in selected)
                    {
                        cancel.ThrowIfCancellationRequested();
                        if(!Current())return;
                        if(!used.Add(item.Path??$"tg:{item.Message!.ChatId}:{item.Message.Id}"))continue;
                        if(item.Path is {} path)
                        {
                            if(!File.Exists(path))continue;
                            if(state.SongQueue.Contains(path,StringComparer.OrdinalIgnoreCase)){already++;continue;}
                            state.SongQueue.Add(path);RefreshQueue();SchedulePreparation(path);Persist();added++;
                        }
                        else if(item.Message is {} file)
                        {
                            if(!SameScope()||!scope.Contains(file.ChatId)||!session!.Chats.TryGetValue(file.ChatId,out var c)||!c.SongScope)
                            {Bubble(stale);break;}
                            using var transfer=CancellationTokenSource.CreateLinkedTokenSource(cancel,telegramLifetime.Token);
                            var local=await session.ImportPresentation(file,transfer.Token);
                            transfer.Token.ThrowIfCancellationRequested();
                            if(!Current()||!SameScope()){Bubble(stale);break;}
                            if(await QueueTelegramFile(local,false,transfer.Token))added++;

                        }
                    }
                }
                finally
                {
                    body.IsEnabled=true;
                    outcome.Text=T("Добавлено","Додано")+" · "+added+T("   Уже в очереди","   Уже в черзі")+" · "+already+
                        T("\nБез изменений или пропущено","\nБез змін або пропущено")+" · "+(selected.Length-added-already);
                    if(Current())Bubble(outcome.Text);
                }
            }));
            apply.Tag="ListApply";body.Children.Add(apply);body.Children.Add(outcome);
        }
        catch(OperationCanceledException){report.Text=T("Поиск остановлен.","Пошук зупинено.");}
        catch(Exception){report.Text=T("Поиск прерван. Проверьте подключение и повторите поиск.","Пошук перервано. Перевірте підключення й повторіть пошук.");}
        finally{summary?.Invoke(report.Text);}
    }
}
