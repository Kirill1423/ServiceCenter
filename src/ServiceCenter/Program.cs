using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using Microsoft.Win32;

namespace ServiceCenter;
public static class Program
{
    [STAThread] public static void Main(string[] args)
    {
        if(args.Length==2&&args[0]=="--output"){var worker=new Application();worker.Run(new OutputWindow(args[1]));return;}
        var data=Environment.GetEnvironmentVariable("SERVICECENTER_DATA")??Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"ServiceCenter");
        using var instance=new System.Threading.Mutex(true,"Local\\ServiceCenter-"+Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(data)))[..16],out bool owned);
        var app=new Application{ShutdownMode=ShutdownMode.OnExplicitShutdown};MainWindow.EnsureDesignResources(app);
        if(!owned){app.Startup+=(_,_)=>{AppDialogs.Message(null,"Программа уже открыта / Програму вже відкрито","Перейдите к открытому окну программы. / Перейдіть до відкритого вікна програми.");app.Shutdown();};app.Run();return;}
        app.DispatcherUnhandledException+=(_,e)=>{AppDialogs.Error(app.MainWindow,"Ошибка / Помилка",e.Exception);e.Handled=true;};
        var splash=new StartupSplash();bool mainCreated=false;
        splash.Closed+=(_,_)=>{if(!mainCreated&&!app.Dispatcher.HasShutdownStarted)app.Shutdown();};
        app.Startup+=StartMain;
        async void StartMain(object sender,StartupEventArgs args)
        {
            app.Startup-=StartMain;
            try
            {
                var store=new StateStore(data);
                if(store.IsFirstRun && !SetupWizard.Start(store)){app.Shutdown();return;}
                var profile=store.Load();
                splash.SetLanguage(profile.Language);
                splash.Show();await app.Dispatcher.InvokeAsync(()=>{},DispatcherPriority.ContextIdle);if(app.Dispatcher.HasShutdownStarted)return;
                var window=new MainWindow(store,profile);app.MainWindow=window;mainCreated=true;
                void Ready(object? source,EventArgs e){window.ContentRendered-=Ready;window.Loaded-=MinimizedReady;splash.Complete();}
                void MinimizedReady(object source,RoutedEventArgs e){if(window.WindowState==WindowState.Minimized)Ready(source,e);}
                window.ContentRendered+=Ready;window.Loaded+=MinimizedReady;window.Show();app.ShutdownMode=ShutdownMode.OnMainWindowClose;
            }
            catch(Exception error){mainCreated=true;splash.Close();AppDialogs.Error(null,"Не удалось запустить программу / Не вдалося запустити програму",error,level:NoticeLevel.Critical);app.Shutdown(1);}
        }
        app.Run();
    }
}
public sealed partial class MainWindow:Window
{
    readonly StateStore store;readonly AppState state;
    readonly DispatcherTimer saveTimer=new(){Interval=TimeSpan.FromMilliseconds(450)};
    readonly Grid panels=new();readonly ContentControl center=new();readonly WrapPanel folders=new();readonly TextBlock status=new();
    string mode;bool ready;Brush bg=null!,surface=null!,fg=null!,muted=null!,accent=null!;
    string T(string ru,string uk)=>state.Language=="uk"?uk:ru;
    public MainWindow(StateStore store):this(store,store.Load()){}
    internal MainWindow(StateStore store,AppState profile)
    {
        this.store=store;state=profile;ApplyMotion();InstallMotion();mode="presenter";state.Mode=mode;
        Title=BuildInfo.WindowTitle(state.Language);MinWidth=1050;MinHeight=700;
        Width=state.Width;Height=state.Height;
        Left=Math.Clamp(state.Left,SystemParameters.VirtualScreenLeft,Math.Max(SystemParameters.VirtualScreenLeft,SystemParameters.VirtualScreenLeft+SystemParameters.VirtualScreenWidth-200));
        Top=Math.Clamp(state.Top,SystemParameters.VirtualScreenTop,Math.Max(SystemParameters.VirtualScreenTop,SystemParameters.VirtualScreenTop+SystemParameters.VirtualScreenHeight-100));
        if(Enum.TryParse<WindowState>(state.WindowState,out var ws))WindowState=ws;
        InitChrome();InitLibrary();InitOutput();InitBible();InitSpeech();InitMusic();InitVideo();InitTelegram();InitPreparation();InitService();Build();Closed+=(_,_)=>noticeHost.Dispose();Loaded+=(s,e)=>RestoreWorkspace();
        if(store.Recovered&&!recoveryPending)ShowNotice(NoticeLevel.Warning,T("Рабочее состояние восстановлено","Робочий стан відновлено"),T("Вывод выключен. Проверьте выбранные материалы.","Виведення вимкнено. Перевірте обрані матеріали."));
        else if(store.Notice!="")ShowNotice(NoticeLevel.Warning,T("Настройки восстановлены","Налаштування відновлено"),T("Настройки восстановлены из копии или сброшены после ошибки чтения.","Налаштування відновлено з копії або скинуто після помилки читання."));
        saveTimer.Tick+=(s,e)=>{saveTimer.Stop();Persist();};
        SizeChanged+=(s,e)=>{if(workspaceBuilt)ApplyWorkspaceLayout();Schedule();};LocationChanged+=(s,e)=>Schedule();StateChanged+=(s,e)=>Schedule();
        Closing+=SaveAndClose;
        InitUpdates();InitComputerLink();
        PreviewKeyDown+=OnKey;
        ready=true;state.CleanExit=false;AddHistory(T("Программа открыта","Програму відкрито"));Persist();
    }
    void Schedule(){if(!ready)return;saveTimer.Stop();saveTimer.Start();}
    void Capture(){if(!ready)return;CaptureService();var r=RestoreBounds;if(!r.IsEmpty){state.Width=r.Width;state.Height=r.Height;state.Left=r.Left;state.Top=r.Top;}state.WindowState=WindowState.ToString();state.Mode=mode;CaptureLayout();}
    void Persist()=>TryPersist();
    bool TryPersist(){try{Capture();store.Save(state);return true;}catch(Exception ex){ReportError(T("Не удалось сохранить рабочее состояние","Не вдалося зберегти робочий стан"),ex,T("Повторить","Повторити"),SaveWork);return false;}}
    void AddHistory(string text){state.History.Add(DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss")+"  "+text);state.History=state.History.TakeLast(100).ToList();Schedule();}
    Layout Layout=>state.Layouts.TryGetValue(mode,out var l)?l:state.Layouts[mode]=new Layout();
    void CaptureLayout()
    {
        if(!workspaceBuilt||panels.ActualWidth<=0)return;
        var l=Layout;
        if(l.BibleVisible&&panels.ColumnDefinitions[0].ActualWidth>0)l.Bible=panels.ColumnDefinitions[0].ActualWidth;
        if(l.QueueVisible&&panels.ColumnDefinitions[4].ActualWidth>0)l.Library=panels.ColumnDefinitions[4].ActualWidth;
        if(l.TelegramVisible&&panels.ColumnDefinitions[6].ActualWidth>0)l.Telegram=panels.ColumnDefinitions[6].ActualWidth;
        l.Work=Math.Max(120,panels.ColumnDefinitions[2].ActualWidth);
        if(l.MaterialsVisible&&panels.RowDefinitions[3].ActualHeight>0)l.Bottom=panels.RowDefinitions[3].ActualHeight;
        l.PixelWidths=true;
    }
    Button Button(string label,Action action){var b=new Button{Content=label,Margin=new Thickness(3),Padding=new Thickness(10,6,10,6)};b.Click+=(s,e)=>action();UiMotion.ButtonFeedback(b);return b;}
    TextBlock Text(string text,bool secondary=false)=>new(){Text=text,TextWrapping=TextWrapping.Wrap,Margin=new Thickness(3,5,3,8),Foreground=secondary?muted:fg};
    StackPanel Stack(params UIElement[] elements){var s=new StackPanel{Margin=new Thickness(12)};foreach(var e in elements)s.Children.Add(e);return s;}
    UIElement Frame(UIElement child,int col,int row=0,int rowspan=1,int colspan=1){var b=new Border{Background=surface,Child=child,Padding=new Thickness(3),CornerRadius=new CornerRadius(8),BorderBrush=new SolidColorBrush(Color.FromRgb(38,50,66)),BorderThickness=new Thickness(1)};Grid.SetColumn(b,col);Grid.SetRow(b,row);Grid.SetRowSpan(b,rowspan);Grid.SetColumnSpan(b,colspan);panels.Children.Add(b);return b;}
    void Build()
    {
        if(workspaceBuilt){RefreshWorkspace();return;}
        Detach(panels);Detach(status);Detach(center);Detach(workScroll);Detach(folders);
        bg=new SolidColorBrush(Color.FromRgb(15,20,29));surface=new SolidColorBrush(Color.FromRgb(24,32,44));fg=new SolidColorBrush(Color.FromRgb(235,242,249));muted=new SolidColorBrush(Color.FromRgb(155,174,194));accent=new SolidColorBrush(Color.FromRgb(32,214,206));
        Background=bg;Foreground=fg;FontSize=state.FontSize;FontFamily=new FontFamily("Segoe UI Variable, Segoe UI");
        Resources.Clear();InstallScrollStyles();
        InstallDesignSystem();songSearch.Style=(Style)FindResource("SearchInput");
        var root=new DockPanel();Content=root;
        workspaceToolbar=new WrapPanel{VerticalAlignment=VerticalAlignment.Center,HorizontalAlignment=HorizontalAlignment.Left};var titleBar=CreateTitleBar();DockPanel.SetDock(titleBar,Dock.Top);root.Children.Add(titleBar);RefreshTitleCommands();
        status.Foreground=muted;status.Margin=new Thickness(12,7,12,7);status.TextTrimming=TextTrimming.CharacterEllipsis;status.SetBinding(FrameworkElement.ToolTipProperty,new System.Windows.Data.Binding("Text"){Source=status});status.Text=T("Вывод выключен • Состояние сохраняется автоматически","Виведення вимкнено • Стан зберігається автоматично");AddStatusStrip(root);
        panels.Children.Clear();panels.ColumnDefinitions.Clear();panels.RowDefinitions.Clear();root.Children.Add(panels);
        var l=Layout;foreach(double v in new[]{l.Bible,5,l.Work,5,l.Library,5,l.Telegram})panels.ColumnDefinitions.Add(new ColumnDefinition{Width=new GridLength(v,v==5?GridUnitType.Pixel:GridUnitType.Star),MinWidth=v==5?5:120});
        panels.RowDefinitions.Add(new RowDefinition{Height=GridLength.Auto});panels.RowDefinitions.Add(new RowDefinition{Height=new GridLength(1,GridUnitType.Star),MinHeight=260});panels.RowDefinitions.Add(new RowDefinition{Height=new GridLength(5)});panels.RowDefinitions.Add(new RowDefinition{Height=new GridLength(Math.Clamp(l.Bottom,90,350)),MinHeight=90});
        bibleFrame=(Border)Frame(BiblePane(),0,0,4);
        searchFrame=(Border)Frame(SearchPane(),2,0,1,3);
        panels.SizeChanged+=(_,_)=>FitWorkspaceRows();searchFrame.SizeChanged+=(_,_)=>FitWorkspaceRows();
        workScroll.Content=center;Frame(MusicWorkspace(),2,1);queueFrame=(Border)Frame(LibraryPane(),4,1);
        telegramFrame=(Border)Frame(TelegramPane(),6,0,4);telegramFrame.Padding=new Thickness(0);telegramFrame.BorderThickness=new Thickness(0);telegramFrame.CornerRadius=new CornerRadius(0);
        foreach(int col in new[]{1,3,5})AddSideSplitter(col);
        var bottomSplit=new GridSplitter{Height=5,HorizontalAlignment=HorizontalAlignment.Stretch,VerticalAlignment=VerticalAlignment.Stretch,Background=bg,ResizeDirection=GridResizeDirection.Rows,ResizeBehavior=GridResizeBehavior.PreviousAndNext};Grid.SetColumn(bottomSplit,2);Grid.SetColumnSpan(bottomSplit,3);Grid.SetRow(bottomSplit,2);bottomSplit.DragCompleted+=(s,e)=>Schedule();panels.Children.Add(bottomSplit);
        materialsFrame=(Border)Frame(MaterialsPane(),2,3,1,3);workspaceBuilt=true;AddPanelCommands();ApplyWorkspaceLayout();Presenter();
    }
    static void Detach(FrameworkElement element){var parent=element.Parent;if(parent is Panel p)p.Children.Remove(element);else if(parent is Decorator d)d.Child=null;else if(parent is ContentControl c)c.Content=null;}
    void Switch(string value){CaptureLayout();mode="presenter";state.Mode=mode;Build();AddHistory(T("Режим: ","Режим: ")+value);}
    void Presenter(){if(settingsRoot!=null&&center.Content==settingsRoot)UiMotion.FadeIn(center);HighlightWorkspaceTab(mode);testPreviewActive=false;if(mode=="presenter"&&presenterDocument!=null){center.Content=PresenterSlides();return;}center.Content=Stack(Text(T("Режим докладчика","Режим доповідача")),EmptyState("lucide-layers",T("Материал не открыт","Матеріал не відкрито"),T("Откройте презентацию или выберите песню из очереди.","Відкрийте презентацію або оберіть пісню з черги."),T("Открыть файл…","Відкрити файл…"),OpenPresentationDialog),Text(T("Предпросмотр • Вывод выключен","Попередній перегляд • Виведення вимкнено"),true),MusicPane());}
    void History(){var list=new ListBox{ItemsSource=state.History.AsEnumerable().Reverse().ToList(),MinHeight=200,MaxHeight=500};center.Content=Stack(Text(T("История — последние 100 действий","Історія — останні 100 дій")),list,Button(T("Очистить историю","Очистити історію"),()=>{state.History.Clear();Persist();History();}));}
    void Trash(){var stack=Stack(Text(T("Корзина категорий","Кошик категорій")),Text(T("Исходные файлы на диске не затрагиваются.","Вихідні файли на диску не змінюються."),true));foreach(var c in state.Categories.Where(c=>c.Deleted).ToList()){var row=new WrapPanel();row.Children.Add(Text(c.Name));row.Children.Add(Button(T("Восстановить","Відновити"),()=>{if(state.Categories.Any(other=>!other.Deleted&&other.Parent==c.Parent&&other.Name==c.Name))c.Name+=" (2)";RestoreFolder(c);AddHistory(T("Восстановлена категория: ","Відновлено категорію: ")+c.Name);RefreshFolders();RefreshMaterials();Persist();Trash();}));row.Children.Add(Button(T("Удалить навсегда","Видалити назавжди"),()=>{ForgetFolder(c);AddHistory(T("Удалена запись категории: ","Видалено запис категорії: ")+c.Name);Persist();Trash();}));stack.Children.Add(row);}AddLibraryTrash(stack);center.Content=new ScrollViewer{Content=stack};}
    void OnKey(object sender,KeyEventArgs e){if(HandleBibleFocusKey(e)){e.Handled=true;return;}if(HandleTelegramInput(e))return;if(HandleVideoKey(e)||HandleBibleKey(e)||HandlePresenterKey(e)){e.Handled=true;return;}foreach(var entry in new[]{(state.SaveKey,(Action)SaveWork),(state.SettingsKey,(Action)Settings),(state.HistoryKey,(Action)History),(state.OpenKey,(Action)OpenPanelSelection),(state.QueueAddKey,(Action)AddPanelSelection),(state.QueueUpKey,(Action)(()=>MovePanelSelection(-1))),(state.QueueDownKey,(Action)(()=>MovePanelSelection(1)))}){try{var g=(KeyGesture)new KeyGestureConverter().ConvertFromString(entry.Item1)!;if(g.Matches(this,e)){entry.Item2();e.Handled=true;return;}}catch{}}}
    ComboBox Options(string[] values,int selected){var box=new ComboBox{Margin=new Thickness(3),ItemsSource=values,SelectedIndex=selected};return box;}
    void Settings()=>OpenSettingsCenter();
}
