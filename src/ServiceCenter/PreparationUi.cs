// SPDX-License-Identifier: GPL-3.0-only
using System.ComponentModel;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;

namespace ServiceCenter;

public sealed class PreparationBadge:INotifyPropertyChanged
{
    static SolidColorBrush Color(byte r,byte g,byte b)
    {
        var brush=new SolidColorBrush(System.Windows.Media.Color.FromRgb(r,g,b));brush.Freeze();return brush;
    }
    static readonly Brush[] colors=[Color(170,185,202),Color(248,195,82),Color(65,216,153),Color(255,111,116)];
    internal PreparationState State {get;private set;}
    public Brush Fill=>colors[(int)State];
    public string Description {get;private set;}="";
    public event PropertyChangedEventHandler? PropertyChanged;
    internal void Update(PreparationState state,bool uk)
    {
        string caption=state switch{
            PreparationState.Ready=>uk?"Готова до відкриття":"Готова к открытию",
            PreparationState.Working=>uk?"Підготовка…":"Подготавливается…",
            PreparationState.Failed=>uk?"Помилка підготовки. Відкрийте для повторної спроби.":"Ошибка подготовки. Откройте для повторной попытки.",
            _=>uk?"Ще не підготовлена":"Ещё не подготовлена"
        };
        if(State==state&&Description==caption)return;
        State=state;Description=caption;
        PropertyChanged?.Invoke(this,new(null));
    }
}

public sealed partial class MainWindow
{
    readonly CancellationTokenSource preparationLifetime=new();
    readonly Dictionary<string,PreparationBadge> badges=new(StringComparer.OrdinalIgnoreCase);
    PreparationWorker? preparation;
    Task? preparationWorker;
    string[] telegramFiles=[];
    long cacheBytes;
    int cacheCount;
    TextBlock? cacheStatus;
    string CacheRoot=>Path.Combine(store.DirectoryPath,"presentation-cache");

    PreparationBadge Badge(string path)
    {
        if(!badges.TryGetValue(path,out var badge))
        {
            badges[path]=badge=new PreparationBadge();
            badge.Update(PreparationState.Waiting,state.Language=="uk");
        }
        return badge;
    }
    Song WithBadge(Song song)
    {
        var badge=Badge(song.Path);
        badge.Update(song.Missing?PreparationState.Failed:badge.State,state.Language=="uk");
        return song with{Preparation=badge};
    }
    void InitPreparation()
    {
        var token=preparationLifetime.Token;
        preparation=new PreparationWorker(new(CacheRoot),
            (path,result)=>Dispatcher.InvokeAsync(()=>{
                if(!token.IsCancellationRequested)Badge(path).Update(result,state.Language=="uk");
            },DispatcherPriority.Background),
            (bytes,count)=>Dispatcher.InvokeAsync(()=>{
                cacheBytes=bytes;cacheCount=count;RefreshCacheUsage();
            },DispatcherPriority.Background));
        Loaded+=(_,_)=>{
            UpdatePreparation();
            preparationWorker=Task.Run(async()=>{
                try{await preparation.Run(token);}
                catch(OperationCanceledException)when(token.IsCancellationRequested){}
                catch(Exception e){_=Dispatcher.InvokeAsync(()=>{if(!closingWindow)ReportError(T("Фоновая подготовка остановлена","Фонову підготовку зупинено"),e);});}
            });
            _=FindTelegramFiles(token);
        };
    }
    async Task FindTelegramFiles(CancellationToken token)
    {
        var root=Path.Combine(TelegramDirectory,"presentations");
        try
        {
            var list=await Task.Run(()=>{
                if(!Directory.Exists(root))return Array.Empty<string>();
                return Directory.EnumerateFiles(root,"*",new EnumerationOptions{RecurseSubdirectories=true,
                    AttributesToSkip=FileAttributes.ReparsePoint,IgnoreInaccessible=true})
                    .TakeWhile(_=>!token.IsCancellationRequested).Where(LibraryService.Supported)
                    .OrderByDescending(File.GetLastWriteTimeUtc).ToArray();
            },token);
            if(token.IsCancellationRequested)return;
            telegramFiles=telegramFiles.Concat(list).Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
            UpdatePreparation();
        }
        catch(Exception ex)when(ex is OperationCanceledException or IOException or UnauthorizedAccessException){}
    }
    void UpdatePreparation()
    {
        if(!IsLoaded||closingWindow||preparation==null)return;
        var paths=libraryList.Items.OfType<Song>().Where(s=>!s.Missing).Select(s=>s.Path)
            .Concat(state.Materials.Where(m=>m.Kind is MaterialKind.Presentation or MaterialKind.Pdf).Select(m=>m.Source))
            .Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
        var frequent=paths.Where(path=>state.OpenCounts.ContainsKey(path))
            .OrderByDescending(path=>state.OpenCounts[path]).Take(100).ToArray();
        var service=ServicePlans.Active(state)?.Steps.SelectMany(s=>s.Items)
            .Where(m=>m.Kind is MaterialKind.Presentation or MaterialKind.Pdf).Select(m=>m.Source).ToArray()??[];
        preparation.Update(new(state.OpenSong,presenterDocument?.CacheKey,state.SongQueue.ToArray(),service,
            telegramFiles,frequent,paths,(long)state.CacheLimitMb*1024*1024,state.PrepareLibrary));
    }
    void SchedulePreparation(string path)
    {
        if(!LibraryService.Supported(path))return;
        preparation?.Changed(path);
    }
    void LocalTelegramFile(string path)
    {
        telegramFiles=telegramFiles.Prepend(path).Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
        UpdatePreparation();
    }
    void RecordOpening(string path,PresenterDocument document)
    {
        preparation?.Opened(path,document.CacheKey);
        Badge(path).Update(document.CacheKey!=null?PreparationState.Ready:PreparationState.Failed,state.Language=="uk");
        if(document.CacheKey==null)return;
        state.OpenCounts[path]=Math.Min(1_000_000,state.OpenCounts.GetValueOrDefault(path)+1);
        if(state.OpenCounts.Count>256)
            state.OpenCounts.Remove(state.OpenCounts.MinBy(item=>item.Value).Key);
    }

    async Task StopPreparation()
    {
        preparationLifetime.Cancel();
        if(auditTask!=null)await auditTask;
        if(preparationWorker!=null)await preparationWorker;
        presenterDocument?.Archive?.Dispose();
        PresentationLoader.CleanProfile();
    }

    void RefreshCacheUsage()
    {
        if(cacheStatus==null)return;
        cacheStatus.Text=T("В кеше","У кеші")+$"   {cacheCount}  ·  {cacheBytes/1048576d:0.#} / {state.CacheLimitMb} "+T("МБ","МБ");
    }
    void CacheSettings(StackPanel form)
    {
        cacheStatus=Text("");form.Children.Add(cacheStatus);RefreshCacheUsage();
        form.Children.Add(Text(T("Максимальный размер кеша, МБ","Максимальний розмір кешу, МБ")));
        int[] sizes=[256,512,1024,2048,4096,8192,16384];
        var limit=Options(sizes.Select(n=>n.ToString()).ToArray(),Array.IndexOf(sizes,state.CacheLimitMb));
        limit.Tag="CacheLimit";form.Children.Add(limit);
        var background=new CheckBox{IsChecked=state.PrepareLibrary,Margin=new Thickness(4,12,4,4),Tag="PrepareLibrary",
            Content=T("Готовить библиотеку и загруженные файлы Telegram в фоне","Готувати бібліотеку та завантажені файли Telegram у фоні")};
        form.Children.Add(background);
        form.Children.Add(Text(T("Текущая песня и очередь готовятся в первую очередь. Когда места мало, старые кадры удаляются автоматически.",
            "Поточна пісня та черга готуються першими. Коли бракує місця, старі кадри видаляються автоматично."),true));
        var apply=Button(T("Применить","Застосувати"),()=>{
            state.CacheLimitMb=int.Parse((string)limit.SelectedItem);
            state.PrepareLibrary=background.IsChecked==true;
            UpdatePreparation();RefreshCacheUsage();
            if(TryPersist())ShowNotice(NoticeLevel.Success,T("Настройки кеша сохранены","Налаштування кешу збережено"));
        });
        apply.Style=(Style)FindResource("AccentButton");form.Children.Add(apply);
        form.Children.Add(Button(T("Очистить кеш…","Очистити кеш…"),()=>AppDialogs.Confirm(this,
            T("Очистить кеш презентаций?","Очистити кеш презентацій?"),
            T("Текущая презентация, оригиналы и резервные копии сохранятся. После очистки до перезапуска будет готовиться только очередь.",
              "Поточна презентація, оригінали та резервні копії залишаться. До перезапуску готуватиметься тільки черга."),
            ()=>preparation?.Clear(),state.Language=="uk")));
        foreach(var value in new[]{PreparationState.Ready,PreparationState.Working,PreparationState.Waiting,PreparationState.Failed})
        {
            var badge=new PreparationBadge();badge.Update(value,state.Language=="uk");
            var row=new DockPanel();
            row.Children.Add(new System.Windows.Shapes.Ellipse{Fill=badge.Fill,Width=8,Height=8,Margin=new Thickness(6,0,8,0)});
            row.Children.Add(Text(badge.Description,true));form.Children.Add(row);
        }
    }
}
