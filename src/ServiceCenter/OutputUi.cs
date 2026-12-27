using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Microsoft.Win32;
namespace ServiceCenter;
public sealed partial class MainWindow
{
    internal Func<List<DisplayInfo>> OutputDisplays {get;set;}=DisplayInfo.All;
    OutputController? output;readonly DispatcherTimer outputTimer=new(){Interval=TimeSpan.FromMilliseconds(400)};readonly TextBlock outputStatus=new();bool outputDeviceLost;
    void InitOutput()
    {
        output=new OutputController(store.DirectoryPath){FadeTime=()=>state.BiblePreviewActive
            ?(state.BibleMotion?MotionTime(state.BibleMotionMs):0)
            :(state.SlidesMotion?MotionTime(state.SlidesMotionMs):0)};outputTimer.Tick+=(s,e)=>{PollProjector();};outputTimer.Start();
        Loaded+=(s,e)=>{
            if(System.Diagnostics.Process.GetCurrentProcess().ProcessName!="ServiceCenter")return;
            var monitor=ComputerSetup.ResolveDisplay(state,OutputDisplays());
            if(monitor!=null){state.OutputDevice=monitor.Device;lastDisplay=monitor;output.Start(monitor,state.OutputColor,OutputBackground());}
        };
        Closed+=(s,e)=>{outputTimer.Stop();output.Dispose();};
    }
    string? OutputBackground(){if(state.OutputImage==null||!File.Exists(state.OutputImage))return null;try{using var stream=File.OpenRead(state.OutputImage);var image=new BitmapImage();image.BeginInit();image.DecodePixelWidth=1920;image.CacheOption=BitmapCacheOption.OnLoad;image.StreamSource=stream;image.EndInit();var png=new PngBitmapEncoder();png.Frames.Add(BitmapFrame.Create(image));using var memory=new MemoryStream();png.Save(memory);return Convert.ToBase64String(memory.ToArray());}catch{return null;}}
    string OutputLabel()=>videoScreen!=null?T("На экране · видео","На екрані · відео"):output?.Connected!=true?T("Вывод не подключён","Виведення не підключено"):output.Live?T("На экране: слайд ","На екрані: слайд ")+output.LiveSlide+" / "+output.LiveTotal+T(" · предпросмотр независим"," · попередній перегляд незалежний"):T("Вывод выключен · выбранный фон","Виведення вимкнено · обране тло");
    void SendToOutput()
    {
        if(outputDeviceLost){ShowNotice(NoticeLevel.Warning,T("Экран отключён","Екран відключено"),T("Ожидаю подключения выбранного экрана.","Очікую підключення вибраного екрана."),actionLabel:T("Настройки экрана","Налаштування екрана"),action:OpenOutputSettings);return;}
        if(presenterDocument==null||center.Content is not FrameworkElement view||!Equals(view.Tag,"PresenterSlides")){status.Text=T("Вывод доступен из режима докладчика, вне тестового просмотра.","Виведення доступне з режиму доповідача, поза тестовим переглядом.");return;}
        var monitor=OutputDisplays().FirstOrDefault(m=>m.Device==state.OutputDevice&&!m.Primary);if(monitor==null){ShowNotice(NoticeLevel.Warning,T("Экран вывода не выбран","Екран виведення не обрано"),T("Выберите второй экран в настройках.","Оберіть другий екран у налаштуваннях."),actionLabel:T("Настройки экрана","Налаштування екрана"),action:OpenOutputSettings);return;}
        try{if(output?.Connected!=true)output!.Start(monitor,state.OutputColor,OutputBackground());output!.Send(PresentationFrame(monitor.Width),previewSlide+1,presenterDocument.Slides.Count);outputDeviceLost=false;
            lastPhoneTitle=(state.BiblePreviewActive?Convert.ToString(presenterDocument.Slides[previewSlide].Tag):presentationTitle)??"";
            outputStatus.Text=OutputLabel();AddHistory(T("Слайд отправлен на экран","Слайд надіслано на екран")+(state.BiblePreviewActive?" · "+presenterDocument.Slides[previewSlide].Tag:""));}catch(Exception e){ReportError(T("Не удалось обновить вывод","Не вдалося оновити виведення"),e);}
    }
    void OutputSettings(StackPanel form)
    {
        form.Children.Add(Text(T("Проектор и второй экран","Проєктор і другий екран")));
        var monitors=OutputDisplays().Where(m=>!m.Primary).ToList();
        var combo=new ComboBox{ItemsSource=monitors,SelectedIndex=monitors.FindIndex(m=>m.Device==state.OutputDevice),Margin=new Thickness(3)};
        form.Children.Add(combo);
        form.Children.Add(Button(T("Применить настройки экрана","Застосувати налаштування екрана"),()=>
        {
            try
            {
                if(combo.SelectedItem is not DisplayInfo monitor){status.Text=T("Второй экран не найден","Другий екран не знайдено");return;}
                state.OutputDevice=monitor.Device;state.AutoSelectOutput=false;lastDisplay=monitor;outputDeviceLost=false;
                var image=OutputBackground();
                output!.Configure(monitor,state.OutputColor,image);output.Start(monitor,state.OutputColor,image);
                Persist();status.Text=T("Окно вывода открыто с фоном. Показ выключен.","Вікно виведення відкрито з тлом. Показ вимкнено.");
            }
            catch(Exception e){ReportError(T("Не удалось обновить вывод","Не вдалося оновити виведення"),e);}
        }));
        form.Children.Add(new TextBlock{Text=T("Локальное видео","Локальне відео"),Style=(Style)FindResource("SectionHeading")});
        var compatibility=new CheckBox{Tag="VideoCompatibility",Content=T("Режим совместимости (WPF)","Режим сумісності (WPF)"),
            IsChecked=state.VideoCompatibility};
        compatibility.Click+=(_,_)=>{
            state.VideoCompatibility=compatibility.IsChecked==true;
            if(!TryPersist()){state.VideoCompatibility=!state.VideoCompatibility;compatibility.IsChecked=state.VideoCompatibility;}
        };
        form.Children.Add(compatibility);
        form.Children.Add(Text(T("По умолчанию используется Windows Composition. Если изображение пропадает или дёргается, включите режим совместимости и откройте видео заново.",
            "Типово використовується Windows Composition. Якщо зображення зникає або сіпається, увімкніть режим сумісності й відкрийте відео знову."),true));
        form.Children.Add(Text(T("Профиль на этом компьютере · ","Профіль на цьому комп’ютері · ")+state.ActiveProjection.Name));
        form.Children.Add(Button(T("Оформление и фон экрана","Оформлення й тло екрана"),()=>SelectSettingsCategory("projection")));
    }
    void OutputShortcutSettings(StackPanel form)
    {
        var fields=new[]{("send",T("На экран","На екран"),state.SendKey),("clear",T("Скрыть","Приховати"),state.ClearKey),("next",T("Далее","Далі"),state.NextKey),("previous",T("Назад","Назад"),state.PreviousKey),("reference",T("Ссылка на стих","Посилання на вірш"),state.BibleReferenceKey),("query",T("Поиск по тексту","Пошук за текстом"),state.BibleQueryKey)};
        var inputs=fields.Select(item=>new TextBox{Text=item.Item3,Tag="OutputShortcut:"+item.Item1}).ToArray();
        for(int i=0;i<fields.Length;i++){form.Children.Add(Text(fields[i].Item2));form.Children.Add(inputs[i]);}
        form.Children.Add(Button(T("Сохранить клавиши показа","Зберегти клавіші показу"),()=>
        {
            try
            {
                var changes=fields.Select((field,index)=>(Id:field.Item1,Value:inputs[index].Text.Trim())).ToArray();ValidateBindings(changes);
                state.SendKey=changes[0].Value;state.ClearKey=changes[1].Value;state.NextKey=changes[2].Value;state.PreviousKey=changes[3].Value;state.BibleReferenceKey=changes[4].Value;state.BibleQueryKey=changes[5].Value;
                RefreshCommandLabels();RefreshBibleFocusKeys();if(TryPersist())ShowNotice(NoticeLevel.Success,T("Клавиши сохранены","Клавіші збережено"));
            }catch(Exception error){ReportError(T("Не удалось сохранить клавиши","Не вдалося зберегти клавіші"),error);}
        }));
    }
    bool HandlePresenterKey(KeyEventArgs e)
    {
        bool Match(string text){if(Enum.TryParse<Key>(text,out var key))return (e.Key==key||e.SystemKey==key)&&Keyboard.Modifiers==ModifierKeys.None;try{return ((KeyGesture)new KeyGestureConverter().ConvertFromString(text)!).Matches(this,e);}catch{return false;}}
        if(center.Content is FrameworkElement{Tag:"Settings"}&&IsTextEditing(e.OriginalSource as DependencyObject))return false;
        if(Match(state.ClearKey)){if(videoScreen!=null)HideVideo();output?.Clear();return true;}
        if(mode!="presenter"||center.Content is not FrameworkElement view||!Equals(view.Tag,"PresenterSlides")||IsTextEditing(e.OriginalSource as DependencyObject))return false;
        if(Match(state.SendKey)){SendToOutput();return true;}
        if(queueSendMode&&queueFrame.IsKeyboardFocusWithin)return false;
        for(DependencyObject? node=e.OriginalSource as DependencyObject;node!=null;node=node is Visual?VisualTreeHelper.GetParent(node):LogicalTreeHelper.GetParent(node))
            if(node is FrameworkElement{Tag:"MusicPlayer"}||e.Key==Key.Space&&node is System.Windows.Controls.Primitives.ButtonBase)return false;
        if(Match(state.NextKey)||e.Key==Key.Space||e.Key==Key.PageDown){StepPreview(1,output?.Live==true);return true;}if(Match(state.PreviousKey)||e.Key==Key.PageUp){StepPreview(-1,output?.Live==true);return true;}return false;
    }
}
