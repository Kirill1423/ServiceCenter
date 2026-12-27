// SPDX-License-Identifier: GPL-3.0-only
using System.IO;
using System.Windows.Media;
using ServiceCenter.Components;
using ServiceCenter.Computers;
using ServiceCenter.Maintenance;

namespace ServiceCenter;

internal sealed record DiagnosticLine(string Name,ServiceLevel Level,string Summary,string Section="",string LocalOnly="");
internal sealed record DiagnosticSnapshot(DateTime Time,List<DiagnosticLine> Lines,bool Ukrainian)
{
    public int Issues=>Lines.Count(x=>x.Level is ServiceLevel.Error or ServiceLevel.Attention);
    internal string Label(ServiceLevel level)=>level switch{
        ServiceLevel.Ready=>Ukrainian?"Готово":"Готово",
        ServiceLevel.Error=>Ukrainian?"Помилка":"Ошибка",
        ServiceLevel.Attention=>Ukrainian?"Перевірити":"Проверить",
        ServiceLevel.Waiting=>Ukrainian?"Очікування":"Ожидание",
        _=>Ukrainian?"Довідка":"Справка"};
    // Export only fixed labels and summaries built from booleans, counters and measurements.
    internal void SaveTo(string file)=>File.WriteAllText(file,Export(),new System.Text.UTF8Encoding(true));
    internal string Export()=>string.Join(Environment.NewLine,new[]{
        BuildInfo.WindowTitle(Ukrainian?"uk":"ru")+" · "+Time.ToString("yyyy-MM-dd HH:mm:ss"),
        "Windows "+Environment.OSVersion.Version+" · "+System.Runtime.InteropServices.RuntimeInformation.OSArchitecture,
        ""}.Concat(Lines.Select(x=>$"[{Label(x.Level)}] {x.Name} · {x.Summary}")));
}

public sealed partial class MainWindow
{
    sealed record DiagnosticFiles(string[] Missing,int Read,string[] Failed,int Unsupported,string[] Fonts,bool BibleOk,bool SpeechOk,bool EngineOk,bool VoiceOk);
    async Task<DiagnosticSnapshot> Diagnose(CancellationToken cancel)
    {
        using var deadline=CancellationTokenSource.CreateLinkedTokenSource(cancel);
        deadline.CancelAfter(TimeSpan.FromSeconds(15));
        var ct=deadline.Token;
        var lines=new List<DiagnosticLine>();
        var files=ServiceFiles.Snapshot(state);
        var profile=state.ActiveProjection;
        var fontNames=state.SongTemplates.Select(x=>x.Font).Append(profile.Font).Append(profile.CitationFont)
            .Append(profile.SongFont??profile.Font).Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
        var translation=state.BiblePrimary;
        var input=state.CaptionInput;int channel=state.CaptionChannel;
        var speechModel=state.CaptionModel;
        var packages=Packages;
        var probe=Task.Run(()=>{
            var missing=files.Missing(ct).ToHashSet(StringComparer.OrdinalIgnoreCase);
            var available=Fonts.SystemFontFamilies.SelectMany(f=>f.FamilyNames.Values.Append(f.Source)).ToHashSet(StringComparer.OrdinalIgnoreCase);
            var absent=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach(var family in fontNames)
                if(!string.IsNullOrWhiteSpace(family)&&!family.Split(',',StringSplitOptions.TrimEntries).Any(available.Contains))
                    absent.Add(family);
            int read=0,other=0;var bad=new List<string>();
            foreach(var file in files.Decks)
            {
                ct.ThrowIfCancellationRequested();
                if(missing.Contains(file))continue;
                if(!file.EndsWith(".pptx",StringComparison.OrdinalIgnoreCase)){other++;continue;}
                try
                {
                    var deck=DeckInspector.Read(file,ct);
                    foreach(string font in deck.Fonts)if(!available.Contains(font))absent.Add(font);
                    read++;
                }
                catch(Exception)when(!ct.IsCancellationRequested){bad.Add(file);}
            }
            bool Installed(ComponentPackage component)=>packages.Version(component)==component.Version;
            bool speech=Installed(ComponentPackage.Speech)&&File.Exists(Path.Combine(Path.GetDirectoryName(packages.Entry(ComponentPackage.Speech))!,"Whisper.net.dll"))&&
                (speechModel switch{"base"=>Installed(ComponentPackage.Base),"small"=>Installed(ComponentPackage.Small),
                    _=>File.Exists(Path.Combine(Path.GetDirectoryName(packages.Entry(ComponentPackage.Speech))!,"models","ggml-tiny.bin"))});
            bool bibleOk=false;
            try{bibleOk=translation!=null&&bible.Books(translation).Count>0;}catch(Exception){}
            return new DiagnosticFiles(missing.ToArray(),read,bad.ToArray(),other,absent.Order().ToArray(),bibleOk,speech,Installed(ComponentPackage.Engine),
                speech&&File.Exists(Path.Combine(AppContext.BaseDirectory,"Unigram","opus.dll")));
        },ct);
        async Task<bool> ModelReady()
        {
            using var limit=CancellationTokenSource.CreateLinkedTokenSource(ct);
            limit.CancelAfter(TimeSpan.FromSeconds(4));
            try{return !string.IsNullOrWhiteSpace(await (ModelProbe?.Invoke(limit.Token)??AskModel([],limit.Token)).WaitAsync(limit.Token));}
            catch(Exception){return false;}
        }
        var model=ModelReady();
        var sound=Task.Run(()=>{try{return !string.IsNullOrWhiteSpace(AudioProbe());}catch(Exception){return false;}},ct);
        var microphone=Task.Run(()=>{try{return CaptionDevices().Any(x=>x.Id==input&&channel>=0&&x.Channels>0&&x.Channels>=channel);}catch(Exception){return false;}},ct);
        loadReader.Read();
        // Wait for the second CPU counter sample without blocking the dispatcher.
        var sample=Task.Delay(2200,ct);
        try{await Task.WhenAll(probe,model,sound,microphone,sample).WaitAsync(ct);}
        catch(Exception)when(!cancel.IsCancellationRequested){}
        cancel.ThrowIfCancellationRequested();
        var local=loadReader.Read();
        for(int i=0;i<10&&local?.Cpu==null&&!ct.IsCancellationRequested;i++)
        {await Task.Delay(100,cancel);local=loadReader.Read();}
        var ok=T("Доступно","Доступно");var off=T("Не подключено","Не підключено");
        void Add(string title,ServiceLevel level,string report,string section="",string detail="")=>lines.Add(new(title,level,report,section,detail));
        void Status(string title,bool ready,string reason,string section,bool optional=false)=>
            Add(title,ready?ServiceLevel.Ready:optional?ServiceLevel.Idle:ServiceLevel.Attention,ready?ok:reason,section);
        Add(T("Роль ПК","Роль ПК"),ServiceLevel.Idle,state.ComparisonPrimary?T("Основной","Основний"):T("Второй","Другий"),"computers");
        var displays=OutputDisplays();
        Add(T("Мониторы","Монітори"),displays.Count>0?ServiceLevel.Ready:ServiceLevel.Error,
            displays.Count+" · "+string.Join(" / ",displays.Select(d=>$"{d.Width} × {d.Height}"+(d.Primary?" *":""))),"output");
        var screen=displays.FirstOrDefault(d=>d.Device==state.OutputDevice&&!d.Primary);
        bool connected=screen!=null&&output?.Connected==true&&!outputDeviceLost;
        Add(T("Проектор","Проєктор"),connected?ServiceLevel.Ready:ServiceLevel.Error,
            connected?$"{screen!.Width} × {screen.Height}":screen==null?T("Выберите второй экран","Виберіть другий екран"):
            T("Окно вывода не подключено","Вікно показу не підключено"),"output");
        bool paired=computerPair?.Saved==true;
        bool online=paired&&computerOnline&&lastFrame!=0&&Environment.TickCount64-lastFrame<4000;
        Status(T("Связь между ПК","Зв’язок між ПК"),online,paired?T("Нет свежих данных","Немає свіжих даних"):T("Пара не настроена","Пару не налаштовано"),"computers",!paired);
        Status(T("Передача материалов","Передавання матеріалів"),TransferReady,off,"comparison",!paired);
        Status("Telegram · Unigram",telegram?.Ready==true&&unigramProcess?.IsRunning==true&&unigramWire?.Responsive==true,off,"telegram",!state.TelegramAutoConnect);
        Status(T("Бот Джарвиса","Бот Джарвіса"),phoneBot?.Ready==true,phoneBot==null?T("Не запущен","Не запущено"):off,"assistant",phoneBot==null);
        Add(T("Управление с телефона","Керування з телефона"),ServiceLevel.Idle,GuardLabel);
        bool remote=assistantPair!=null||WaitingForModel;
        Status(remote?"Ollama · "+T("второй ПК","другий ПК"):"Ollama · "+T("этот ПК","цей ПК"),model.IsCompletedSuccessfully&&model.Result,
            T("Проверьте сервер и выбранную модель","Перевірте сервер і вибрану модель"),"assistant");
        var speech=(computerCaption??speechReceiver?.Buffer.Snapshot())?.State;
        Status(T("Субтитры","Субтитри"),speech=="connected",speech=="paused"?T("Пауза","Пауза"):off,"speech",speech is null or "stopped" or "paused");
        Status(T("Выход звука","Вихід звуку"),sound.IsCompletedSuccessfully&&sound.Result,T("Нет устройства по умолчанию","Немає типового пристрою"),"music");
        Status(T("Вход субтитров","Вхід субтитрів"),microphone.IsCompletedSuccessfully&&microphone.Result,
            input.Length==0?T("Не выбран","Не вибрано"):T("Проверьте устройство и канал","Перевірте пристрій і канал"),"speech",input.Length==0);
        if(probe.IsCompletedSuccessfully)
        {
            var data=probe.Result;
            var optional=T("Компонент не установлен или устарел","Компонент не встановлено або застарів");
            Status("Ollama · "+T("компонент ПК","компонент ПК"),data.EngineOk,optional,"components",true);
            Status("Whisper · "+T("модель и движок","модель і рушій"),data.SpeechOk,optional,"components",input.Length==0);
            Status("Telegram · "+T("голосовые","голосові"),data.VoiceOk,T("Нужны Whisper и Opus","Потрібні Whisper і Opus"),"components",true);
            Status(T("Перевод Библии","Переклад Біблії"),data.BibleOk,T("Выберите доступный перевод","Виберіть доступний переклад"),"bible");
            string LocalFiles(string[] paths)=>string.Join(" · ",paths.Take(10).Select(Path.GetFileName))+(paths.Length>10?" …":"");
            var total=files.Decks.Concat(files.Tracks).Concat(files.Other).Distinct(StringComparer.OrdinalIgnoreCase).Count();
            Add(T("Материалы","Матеріали"),data.Missing.Length>0?ServiceLevel.Error:total==0?ServiceLevel.Idle:ServiceLevel.Ready,
                T("Файлов","Файлів")+$" {total} · "+T("недоступно","недоступно")+$" {data.Missing.Length}", detail:LocalFiles(data.Missing));
            Add("PowerPoint · PPTX",data.Failed.Length>0?ServiceLevel.Attention:data.Read>0?ServiceLevel.Ready:ServiceLevel.Idle,
                T("Прочитано","Прочитано")+$" {data.Read} · "+T("ошибок","помилок")+$" {data.Failed.Length} · "+T("другие форматы","інші формати")+$" {data.Unsupported}","maintenance",LocalFiles(data.Failed));
            Add(T("Шрифты","Шрифти"),data.Fonts.Length==0?ServiceLevel.Ready:ServiceLevel.Attention,
                T("Отсутствуют","Відсутні")+" · "+data.Fonts.Length,"templates",string.Join(", ",data.Fonts.Take(30)));
            if(files.Links>0)Add("YouTube",ServiceLevel.Attention,T("Проверьте вручную","Перевірте вручну")+" · "+files.Links);
        }
        else Add(T("Файлы и компоненты","Файли та компоненти"),ServiceLevel.Attention,T("Проверка не завершена. Проверьте доступ к диску.","Перевірку не завершено. Перевірте доступ до диска."));
        void Load(string label,MachineLoad? data)
        {
            static string P(int? n)=>n.HasValue?n+"%":"—";
            static string Ram(int? n,int? total)=>n.HasValue?$"{n/1024d:0.0}/{total/1024d:0.0} GB":"—";
            if(data?.Valid!=true){Add(label,ServiceLevel.Idle,T("Нет данных","Немає даних"));return;}
            Add(label,ServiceLevel.Idle,$"CPU {P(data.Cpu)} · RAM {Ram(data.Memory,data.MemoryTotal)} · GPU {P(data.Gpu)} · VRAM {Ram(data.Video,data.VideoTotal)} · "+(data.Temperature is int t?t+" °C":"—"));
        }
        Load(T("Нагрузка · этот ПК","Навантаження · цей ПК"),local);
        if(online)Load(T("Нагрузка · второй ПК","Навантаження · другий ПК"),peerReport?.Load);
        return new(DateTime.Now,lines,state.Language=="uk");
    }
}
