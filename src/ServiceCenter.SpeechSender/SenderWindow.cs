using System.IO;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Microsoft.Win32;
using NAudio.CoreAudioApi;
using ServiceCenter.Speech;

namespace ServiceCenter.SpeechSender;

public sealed record InputDevice(string Id,string Name,int Channels){public override string ToString()=>Name;}
public sealed record SenderSettings(string Model,string Device,int Channel,int Threads);
public sealed class SenderWindow:Window
{
    [System.Runtime.InteropServices.DllImport("dwmapi.dll")]static extern int DwmSetWindowAttribute(IntPtr window,int attribute,ref int value,int size);
    public const string ModelHash="BE07E048E1E599AD46341C8D2A135645097A538221678B7ACDD1B1919C6E1B21";
    public const string ModelUrl="https://huggingface.co/ggerganov/whisper.cpp/resolve/5359861c739e955e79d9a303bcbc70fb988958b1/ggml-tiny.bin";
    readonly TextBox pairing=new(){MaxHeight=90,TextWrapping=TextWrapping.Wrap,VerticalScrollBarVisibility=ScrollBarVisibility.Auto},model=new();readonly ComboBox devices=new(),channels=new(),threads=new();readonly TextBlock status=new(){TextWrapping=TextWrapping.Wrap},metrics=new(){TextWrapping=TextWrapping.Wrap};readonly ProgressBar level=new(){Minimum=0,Maximum=1,Height=8};readonly Button start=new(),stop=new(),download=new();
    readonly string directory=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"ServiceCenter.SpeechSender");CancellationTokenSource? cancellation,downloadCancellation;Task? running,downloading;bool closing;RecognitionSession? currentSession;
    readonly System.Windows.Threading.DispatcherTimer meter=new(){Interval=TimeSpan.FromMilliseconds(150)};
    readonly List<Control> editors=new();
    public SenderWindow(string? selectedModel=null)
    {
        Title="Распознавание речи / Розпізнавання мовлення · 0.10.0";Width=Math.Min(820,SystemParameters.WorkArea.Width);Height=Math.Min(830,SystemParameters.WorkArea.Height);MinWidth=Math.Min(650,Width);MinHeight=Math.Min(620,Height);WindowStartupLocation=WindowStartupLocation.CenterScreen;FontSize=14;Icon=new BitmapImage(new Uri("pack://application:,,,/ServiceCenter.SpeechSender;component/logo.png"));
        Background=(Brush)FindResource("AppBackground");Foreground=(Brush)FindResource("AppText");FontFamily=new FontFamily("Segoe UI Variable, Segoe UI");Resources["ScrollRailBrush"]=Background;Resources["ScrollGripBrush"]=FindResource("AppMuted");Resources["ScrollActiveBrush"]=FindResource("AppAccent");
        SourceInitialized+=(_,_)=>{if(OperatingSystem.IsWindowsVersionAtLeast(10,0,22000)){int dark=1;DwmSetWindowAttribute(new System.Windows.Interop.WindowInteropHelper(this).Handle,20,ref dark,4);}};
        var form=new StackPanel{Margin=new Thickness(24)};form.Children.Add(new TextBlock{Text="Распознавание речи · RU/UK",FontSize=24,FontWeight=FontWeights.SemiBold,Margin=new Thickness(0,0,0,12)});
        Add("Для связи с местным «Центром служения» оставьте поле пустым / Для місцевого підключення залиште поле порожнім",pairing);Add("Аудиовход / Аудіовхід",devices);devices.SelectionChanged+=(_,_)=>UpdateChannels();
        var refresh=Button("Обновить устройства / Оновити пристрої",RefreshDevices);editors.Add(refresh);form.Children.Add(refresh);Add("Канал: 0 — смешать доступные / Канал: 0 — змішати доступні",channels);
        Add("Многоязычная модель Whisper / Багатомовна модель Whisper",model);var chooseModel=Button("Выбрать модель… / Обрати модель…",()=>{var file=new OpenFileDialog{Filter="Whisper GGML|*.bin"};if(file.ShowDialog(this)==true)model.Text=file.FileName;});editors.Add(chooseModel);form.Children.Add(chooseModel);
        download.Content="Загрузить бесплатную tiny / Завантажити безкоштовну tiny";download.Click+=async(_,_)=>{downloading=Download();try{await downloading;}finally{downloading=null;}};form.Children.Add(download);
        threads.ItemsSource=Enumerable.Range(1,Math.Clamp(Environment.ProcessorCount,1,16));threads.SelectedItem=Math.Clamp(Environment.ProcessorCount/2,1,4);Add("Потоки CPU / Потоки CPU",threads);
        var buttons=new WrapPanel{Margin=new Thickness(0,15,0,12)};start.Content="Начать / Почати";start.Style=(Style)FindResource("AccentButton");start.Click+=async(_,_)=>await Start();stop.Content="Остановить / Зупинити";stop.IsEnabled=false;stop.Click+=async(_,_)=>await Stop();buttons.Children.Add(start);buttons.Children.Add(stop);form.Children.Add(buttons);form.Children.Add(level);form.Children.Add(status);form.Children.Add(metrics);
        form.Children.Add(new TextBlock{Text="Звук и текст не записываются в файлы. На компьютер оператора передаётся только текст по локальной сети. Язык определяется автоматически. Скорость и точность нужно проверить на вашей речи и оборудовании.",Foreground=(Brush)FindResource("AppMuted"),TextWrapping=TextWrapping.Wrap,Margin=new Thickness(0,18,0,0)});
        Content=new ScrollViewer{Content=form,VerticalScrollBarVisibility=ScrollBarVisibility.Auto,HorizontalScrollBarVisibility=ScrollBarVisibility.Disabled};RefreshDevices();Restore();
        if(selectedModel!=null&&Path.IsPathFullyQualified(selectedModel)&&File.Exists(selectedModel))model.Text=selectedModel;
        Closing+=async(_,e)=>{if(closing)return;e.Cancel=true;closing=true;await Stop();await Dispatcher.InvokeAsync(Close,System.Windows.Threading.DispatcherPriority.Background);};
        meter.Tick+=(_,_)=>level.Value=currentSession?.Level??0;meter.Start();Closed+=(_,_)=>meter.Stop();
        void Add(string caption,UIElement value){form.Children.Add(new TextBlock{Text=caption,TextWrapping=TextWrapping.Wrap,Foreground=(Brush)FindResource("AppMuted"),Margin=new Thickness(3,12,3,4)});form.Children.Add(value);}
    }
    Button Button(string caption,Action action){var value=new Button{Content=caption,Margin=new Thickness(3),Padding=new Thickness(10,6,10,6)};value.Click+=(_,_)=>action();return value;}
    void RefreshDevices()
    {
        try{using var list=new MMDeviceEnumerator();var values=new List<InputDevice>();foreach(var device in list.EnumerateAudioEndPoints(DataFlow.Capture,DeviceState.Active)){using(device){using var client=device.AudioClient;values.Add(new(device.ID,device.FriendlyName,client.MixFormat.Channels));}}devices.ItemsSource=values;devices.SelectedIndex=values.Count>0?0:-1;status.Text=values.Count==0?"Нет доступного аудиовхода / Немає доступного аудіовходу":"Остановлено / Зупинено";}
        catch(Exception e){status.Text=e.Message;}
    }
    void UpdateChannels(){channels.ItemsSource=Enumerable.Range(0,(devices.SelectedItem as InputDevice)?.Channels+1??1);channels.SelectedIndex=0;}
    void Restore()
    {
        string bundled=Path.Combine(AppContext.BaseDirectory,"models","ggml-tiny.bin");model.Text=File.Exists(bundled)?bundled:Path.Combine(directory,"models","ggml-tiny.bin");
        try{string file=Path.Combine(directory,"settings.json");if(!File.Exists(file))return;var saved=JsonSerializer.Deserialize<SenderSettings>(File.ReadAllText(file));if(saved==null)return;model.Text=saved.Model;devices.SelectedItem=((List<InputDevice>)devices.ItemsSource).FirstOrDefault(d=>d.Id==saved.Device);if(devices.SelectedItem!=null)channels.SelectedItem=Math.Clamp(saved.Channel,0,((InputDevice)devices.SelectedItem).Channels);threads.SelectedItem=Math.Clamp(saved.Threads,1,Math.Clamp(Environment.ProcessorCount,1,16));}catch(Exception e){status.Text=e.Message;}
    }
    async Task Start()
    {
        if(running!=null)return;
        try
        {
            Controls(false);stop.IsEnabled=false;
            SpeechPairing code;
            if(string.IsNullOrWhiteSpace(pairing.Text))
            {
                try{code=await LocalSpeechLink.Read(CancellationToken.None);}
                catch(Exception){throw new InvalidOperationException("Включите субтитры в «Настройки → Компьютеры» на этом ПК / Увімкніть субтитри в «Налаштування → Комп’ютери» на цьому ПК.");}
                if(!IsLoaded||closing)return;
            }
            else code=SpeechPairing.Parse(pairing.Text);
            if(devices.SelectedItem is not InputDevice input)throw new InvalidOperationException("Выберите аудиовход / Оберіть аудіовхід");if(!File.Exists(model.Text))throw new FileNotFoundException("Выберите или загрузите модель / Оберіть або завантажте модель");
            if(Path.GetFileName(model.Text).Contains(".en.",StringComparison.OrdinalIgnoreCase))throw new InvalidOperationException("Для RU/UK нужна многоязычная модель / Для RU/UK потрібна багатомовна модель");
            int selected=(int)(channels.SelectedItem??0),cpu=(int)threads.SelectedItem;string path=model.Text;
            Directory.CreateDirectory(directory);File.WriteAllText(Path.Combine(directory,"settings.json"),JsonSerializer.Serialize(new SenderSettings(path,input.Id,selected,cpu)));
            cancellation=new();Controls(false);var session=currentSession=new RecognitionSession();session.Status+=text=>Dispatcher.BeginInvoke(()=>status.Text=text);session.Metrics+=(value,seconds,dropped)=>Dispatcher.BeginInvoke(()=>{metrics.Text=$"Обработка / Обробка: {seconds:F1} с · пропущено / пропущено: {dropped}";});
            running=Task.Run(()=>session.Run(code,path,input.Id,selected-1,cpu,cancellation.Token));await running;
        }catch(OperationCanceledException){}catch(Exception e){status.Text=e.Message;}
        finally{running=null;currentSession=null;cancellation?.Dispose();cancellation=null;Controls(true);level.Value=0;}
    }
    async Task Stop(){cancellation?.Cancel();downloadCancellation?.Cancel();if(running!=null)try{await running;}catch(OperationCanceledException){}catch(Exception e){status.Text=e.Message;}if(downloading!=null)await downloading;status.Text="Остановлено / Зупинено";}
    void Controls(bool stopped){start.IsEnabled=stopped;stop.IsEnabled=!stopped;devices.IsEnabled=stopped;channels.IsEnabled=stopped;threads.IsEnabled=stopped;model.IsEnabled=stopped;pairing.IsEnabled=stopped;download.IsEnabled=stopped;foreach(var editor in editors)editor.IsEnabled=stopped;}
    async Task Download()
    {
        Controls(false);downloadCancellation=new();string folder=Path.Combine(directory,"models");string target=Path.Combine(folder,"ggml-tiny.bin"),pending=target+".download";
        try{Directory.CreateDirectory(folder);status.Text="Загрузка модели 74 MiB / Завантаження моделі 74 MiB…";using var http=new HttpClient{Timeout=TimeSpan.FromMinutes(15)};using(var input=await http.GetStreamAsync(ModelUrl,downloadCancellation.Token))using(var output=File.Create(pending))await input.CopyToAsync(output,downloadCancellation.Token);using(var file=File.OpenRead(pending))if(Convert.ToHexString(await SHA256.HashDataAsync(file,downloadCancellation.Token))!=ModelHash)throw new InvalidDataException("Контрольная сумма модели не совпала / Контрольна сума моделі не збіглася");File.Move(pending,target,true);model.Text=target;status.Text="Модель готова / Модель готова";}
        catch(OperationCanceledException){status.Text="Загрузка отменена / Завантаження скасовано";}catch(Exception e){status.Text=e.Message;}finally{if(File.Exists(pending))File.Delete(pending);downloadCancellation.Dispose();downloadCancellation=null;Controls(true);}
    }
}
