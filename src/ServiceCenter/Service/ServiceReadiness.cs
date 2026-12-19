// SPDX-License-Identifier: GPL-3.0-only
using System.IO;
using NAudio.CoreAudioApi;
using ServiceCenter.Comparison;
using ServiceCenter.Telegram.Unigram;

namespace ServiceCenter;

internal enum ServiceLevel { Ready, Idle, Waiting, Attention, Error }
internal sealed record ServiceRow(string Id,string Title,ServiceLevel Level,string Summary,string Details,string? Settings=null);
internal sealed record ServiceFiles(string[] Decks,string[] Tracks,string[] Other,int Links)
{
    internal static ServiceFiles Snapshot(AppState state)
    {
        var items=state.PlanMode?ServicePlans.Active(state)?.Steps.SelectMany(s=>s.Items).ToList()??[]:[];
        IEnumerable<string> paths=state.PlanMode?items.Where(m=>m.Kind is MaterialKind.Presentation or MaterialKind.Pdf).Select(m=>m.Source):state.SongQueue;
        var decks=paths.Append(state.OpenSong).OfType<string>().Where(p=>!string.IsNullOrEmpty(p)).Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
        var tracks=decks.Select(path=>state.SongTracks.GetValueOrDefault(path)).OfType<string>()
            .Concat(items.Where(i=>i.Kind==MaterialKind.Music).Select(m=>m.Source)).ToArray();
        return new(decks,tracks.Where(p=>SelectedVideo.ParseLink(p)==null).Distinct(StringComparer.OrdinalIgnoreCase).ToArray(),
            items.Where(m=>m.Kind is MaterialKind.Picture or MaterialKind.Video).Select(m=>m.Source).Distinct(StringComparer.OrdinalIgnoreCase).ToArray(),
            tracks.Count(p=>SelectedVideo.ParseLink(p)!=null)+items.Count(i=>i.Kind==MaterialKind.YouTube));
    }
    internal string[] Missing(CancellationToken token)
    {
        var missing=new List<string>();
        foreach(var path in Decks.Concat(Tracks).Concat(Other).Distinct(StringComparer.OrdinalIgnoreCase))
        {
            token.ThrowIfCancellationRequested();
            try{if(new FileInfo(path).Length>0)continue;}
            catch(Exception e)when(e is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException){}
            missing.Add(path);
        }
        return missing.ToArray();
    }
    internal bool Matches(ServiceFiles other)=>Links==other.Links&&Decks.SequenceEqual(other.Decks)&&
        Tracks.SequenceEqual(other.Tracks)&&Other.SequenceEqual(other.Other);
}
public sealed partial class MainWindow
{
    readonly Dictionary<string,(int Count,DateTime Time)> comparisonChecks=new(StringComparer.OrdinalIgnoreCase);
    readonly Dictionary<string,ServiceLevel> lastLevels=new();
    CancellationTokenSource? serviceCheck;
    long nextServiceProbe;
    ServiceFiles? checkedFiles;
    HashSet<string> missingFiles=new(StringComparer.OrdinalIgnoreCase);
    string? checkedDevice,checkedModel,probeProblem;
    bool probed;
    internal Func<string?> AudioProbe {get;set;}=DefaultSpeaker;
    internal Func<CancellationToken,Task<string>>? ModelProbe {get;set;}
    static string? DefaultSpeaker()
    {
        using var enumerator=new MMDeviceEnumerator();
        using var device=enumerator.GetDefaultAudioEndpoint(DataFlow.Render,Role.Multimedia);
        return device.State==DeviceState.Active?device.FriendlyName:null;
    }
    void RecordComparisons(string?[] paths,int[] counts)
    {
        comparisonChecks.Clear();
        for(int i=0;i<Math.Min(paths.Length,counts.Length);i++)
            if(paths[i] is {} path)comparisonChecks[path]=(counts[i],DateTime.Now);
    }
    void StopServiceChecks()
    {
        serviceTimer.Stop();serviceCheck?.Cancel();serviceCheck=null;
        lastLevels.Clear();probed=false;checkedFiles=null;probeProblem=null;
    }
    void CheckService(bool force=false)
    {
        if(closingWindow||!ServiceRunning&&serviceWindow==null)return;
        if(ServiceRunning)CheckTelegramRetry();
        var files=ServiceFiles.Snapshot(state);
        bool changed=checkedFiles==null||!files.Matches(checkedFiles);
        if(force||serviceCheck==null&&(changed||Environment.TickCount64>=nextServiceProbe))
        {
            serviceCheck?.Cancel();
            serviceCheck=new CancellationTokenSource();
            _=ProbeService(files,serviceCheck);
        }
        RefreshServiceRows(files);
    }
    async Task ProbeService(ServiceFiles files,CancellationTokenSource source)
    {
        using(source)
        {
            var token=source.Token;
            try
            {
                using var timeout=CancellationTokenSource.CreateLinkedTokenSource(token);
                timeout.CancelAfter(TimeSpan.FromSeconds(6));
                async Task<string?> Model()
                {
                    using var limit=CancellationTokenSource.CreateLinkedTokenSource(timeout.Token);
                    limit.CancelAfter(TimeSpan.FromSeconds(3));
                    try{return await (ModelProbe?.Invoke(limit.Token)??AskModel([],limit.Token)).WaitAsync(limit.Token);}
                    catch(Exception){return null;}
                }
                var assistant=Model();
                var audio=Task.Run(()=>{try{return AudioProbe();}catch(Exception){return null;}},token);
                var check=Task.Run(()=>files.Missing(timeout.Token),token);
                await Task.WhenAll(assistant,audio,check).WaitAsync(timeout.Token);
                if(token.IsCancellationRequested)return;
                checkedDevice=await audio;checkedModel=await assistant;
                missingFiles=new(await check,StringComparer.OrdinalIgnoreCase);probeProblem=null;
            }
            catch(Exception)when(token.IsCancellationRequested){}
            catch(Exception)
            {probeProblem=T("Не удалось завершить проверку. Проверьте доступ к дискам и повторите.","Не вдалося завершити перевірку. Перевірте доступ до дисків і повторіть.");}
            finally
            {
                if(serviceCheck==source)
                {
                    serviceCheck=null;nextServiceProbe=Environment.TickCount64+12000;
                    if(!closingWindow){checkedFiles=files;probed=true;RefreshServiceRows(ServiceFiles.Snapshot(state));}
                }
            }
        }
    }
    List<ServiceRow> ServiceRows(ServiceFiles files)
    {
        var rows=new List<ServiceRow>();
        string absent=T("Не подключено","Не підключено"),wait=T("Проверка…","Перевірка…");
        void Add(string id,string title,ServiceLevel level,string summary,string details="",string? settings=null)
            =>rows.Add(new(id,title,level,summary,details,settings));
        var display=OutputDisplays().FirstOrDefault(d=>!d.Primary&&d.Device==state.OutputDevice);
        bool outputReady=display!=null&&output?.Connected==true&&!outputDeviceLost;
        Add("screen",T("Проектор","Проєктор"),outputReady?ServiceLevel.Ready:ServiceLevel.Error,
            outputReady?$"{display!.Width} × {display.Height}":display==null?T("Нет выбранного экрана","Немає вибраного екрана"):T("Нет связи с окном вывода","Немає зв’язку з вікном показу"),
            display?.ToString()??T("Подключите второй экран и выберите его в настройках вывода.","Підключіть другий екран і виберіть його в налаштуваннях показу."),"output");
        Add("peer",T("Второй компьютер","Другий комп’ютер"),TransferReady?ServiceLevel.Ready:ServiceLevel.Idle,
            TransferReady?T("Обмен доступен","Обмін доступний"):absent,
            T("Проверяется канал передачи материалов. Субтитры подключаются отдельно.","Перевіряється канал передавання матеріалів. Субтитри підключаються окремо."),"comparison");
        bool online=telegram?.Ready==true&&unigramProcess?.IsRunning==true&&unigramWire?.Responsive==true;
        Add("telegram","Telegram",online?ServiceLevel.Ready:unigramConnecting?ServiceLevel.Waiting:ServiceLevel.Idle,
            online?T("Клиент отвечает","Клієнт відповідає"):unigramConnecting?T("Подключение…","Підключення…"):absent,
            T("Проверяется ответ встроенного клиента и вход в аккаунт. Доставка сообщений и доступ в интернет не проверяются.",
              "Перевіряється відповідь вбудованого клієнта та вхід в обліковий запис. Доставка повідомлень і доступ до інтернету не перевіряються."),"telegram");
        var speech=speechReceiver?.Buffer.Snapshot().State;
        Add("speech",T("Субтитры","Субтитри"),speech=="connected"?ServiceLevel.Ready:ServiceLevel.Idle,
            speech switch{"connected"=>T("Источник подключён","Джерело підключено"),"paused"=>T("Пауза","Пауза"),"waiting"=>T("Ожидаю источник","Очікую джерело"),_=>absent},
            T("Текст виден только оператору.","Текст бачить лише оператор."),"speech");
        bool valid=probed&&probeProblem==null;
        var pending=probeProblem==null?ServiceLevel.Waiting:ServiceLevel.Attention;
        string pendingText=probeProblem==null?wait:T("Проверьте повторно","Перевірте повторно");
        Add("model",T("Джарвис","Джарвіс"),!valid?pending:checkedModel==null?ServiceLevel.Idle:ServiceLevel.Ready,
            !valid?pendingText:checkedModel??T("Модель недоступна","Модель недоступна"),
            probeProblem??T("Проверяется наличие выбранной модели без генерации текста. Ручное управление доступно всегда.",
                "Перевіряється наявність вибраної моделі без генерації тексту. Ручне керування доступне завжди."),"assistant");
        Add("sound",T("Выход звука","Вихід звуку"),!valid?pending:checkedDevice==null?ServiceLevel.Error:ServiceLevel.Ready,
            !valid?pendingText:checkedDevice??T("Нет устройства","Немає пристрою"),
            probeProblem??T("Проверяется устройство Windows по умолчанию. Тестовый звук не воспроизводится.",
                "Перевіряється стандартний пристрій Windows. Тестовий звук не відтворюється."));
        bool known=valid&&checkedFiles!=null&&checkedFiles.Matches(files);
        void Files(string id,string title,string[] paths,bool deck)
        {
            if(paths.Length==0){Add(id,title,ServiceLevel.Idle,T("Нет файлов","Немає файлів"));return;}
            if(!known){Add(id,title,pending,pendingText,probeProblem??"");return;}
            var errors=new List<string>();int failed=0;
            foreach(var path in paths)
            {
                string? reason=null;
                if(missingFiles.Contains(path)){failed++;reason=T("Нет файла","Немає файлу");}
                else if(deck)
                {
                    var badge=Badge(path);
                    if(badge.State!=PreparationState.Ready)reason=badge.Description;
                    if(badge.State==PreparationState.Failed)failed++;
                }
                if(reason!=null)errors.Add(reason+" · "+path);
            }
            var level=failed>0?ServiceLevel.Error:errors.Count>0?ServiceLevel.Attention:ServiceLevel.Ready;
            Add(id,title,level,(deck?T("Готово · ","Готово · "):T("Доступно · ","Доступно · "))+(paths.Length-errors.Count)+" / "+paths.Length,
                string.Join("\n",errors.Count>0?errors:paths.AsEnumerable()));
        }
        Files("slides",T("Презентации и PDF","Презентації та PDF"),files.Decks,true);
        Files("tracks",T("Музыка и сопровождение","Музика та супровід"),files.Tracks,false);
        if(files.Other.Length>0)Files("media",T("Фото и видео","Фото та відео"),files.Other,false);
        if(files.Links>0)Add("links","YouTube",ServiceLevel.Attention,T("Проверьте вручную · ","Перевірте вручну · ")+files.Links,
            T("Для воспроизведения нужен интернет.","Для відтворення потрібен інтернет."));
        var songs=files.Decks.Where(SongComparison.Supported).ToArray();
        int differences=0,compared=0;
        var comparisons=new List<string>();
        foreach(var song in songs)
        {
            string result=T("Нет сверки","Немає звірки");
            if(comparisonChecks.TryGetValue(song,out var last)&&last.Count>=0)
            {
                compared++;if(last.Count>0)differences++;
                result=last.Time.ToString("HH:mm")+" · "+T("различий ","розбіжностей ")+last.Count;
            }
            comparisons.Add(Path.GetFileName(song)+" · "+result);
        }
        Add("compare",T("Последняя сверка песен","Остання звірка пісень"),
            differences>0?ServiceLevel.Attention:compared==0?ServiceLevel.Idle:compared==songs.Length?ServiceLevel.Ready:ServiceLevel.Attention,
            differences>0?T("Песен с отличиями · ","Пісень з відмінностями · ")+differences:
            compared==0?T("Нет результатов","Немає результатів"):T("Совпало · ","Збіглося · ")+compared+" / "+songs.Length,
            T("Результаты последнего ручного сравнения. После изменения файлов повторите сверку.",
              "Результати останнього ручного порівняння. Після зміни файлів повторіть звірку.")+"\n"+string.Join("\n",comparisons),"compare");
        return rows;
    }
}
