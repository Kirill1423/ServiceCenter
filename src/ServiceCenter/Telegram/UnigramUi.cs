// SPDX-License-Identifier: GPL-3.0-only
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using ServiceCenter.Telegram;
using ServiceCenter.Telegram.Unigram;
namespace ServiceCenter;

public sealed partial class MainWindow
{
    readonly ContentControl unigramView=new(){HorizontalContentAlignment=HorizontalAlignment.Stretch,VerticalContentAlignment=VerticalAlignment.Stretch};
    string? unigramEmptyMessage;
    UnigramProcess? unigramProcess;NativeDockHost? unigramDock;UnigramWire? unigramWire;bool unigramConnecting;
    string UnigramExecutable
    {
        get
        {
#if DEBUG
            var development=Environment.GetEnvironmentVariable("SERVICECENTER_UNIGRAM_EXE");
            if(!string.IsNullOrWhiteSpace(development)&&Path.IsPathFullyQualified(development))return development;
#endif
            return Path.Combine(AppContext.BaseDirectory,"Unigram","Telegram.exe");
        }
    }
    void InitTelegram()
    {
        InitChatNotices();
        var statusProperty=System.ComponentModel.DependencyPropertyDescriptor.FromProperty(TextBlock.TextProperty,typeof(TextBlock));
        EventHandler changed=(_,_)=>{if(!string.IsNullOrWhiteSpace(telegramStatus.Text))status.Text=telegramStatus.Text;};statusProperty.AddValueChanged(telegramStatus,changed);Closed+=(_,_)=>statusProperty.RemoveValueChanged(telegramStatus,changed);
        Loaded+=(s,e)=>{if(!telegramStartupAttempted){telegramStartupAttempted=true;if(state.TelegramAutoConnect)_=TelegramConnect();}};
    }
    void OpenTelegramSettings(){Settings();SelectSettingsCategory("telegram");}
    UIElement UnigramEmptyState(string? message=null)
    {
        unigramEmptyMessage=message;
        var empty=(FrameworkElement)EmptyState("fluent-chat","Telegram",message??T("Чаты, сообщения и файлы откроются здесь после подключения.","Чати, повідомлення та файли відкриються тут після підключення."),T("Открыть настройки Telegram","Відкрити налаштування Telegram"),OpenTelegramSettings);empty.Tag="UnigramEmptyState";return empty;
    }
    void RefreshUnigramPlaceholder(){RefreshAssistant();if(unigramView.Content is FrameworkElement{Tag:"UnigramEmptyState"})unigramView.Content=UnigramEmptyState(unigramEmptyMessage);}
    UIElement TelegramPane()
    {
        unigramView.Content??=UnigramEmptyState();Detach(unigramView);
        var panel=new Grid{Margin=new Thickness(0),Tag="TelegramPane"};BuildAssistant(panel);return panel;
    }
    async Task TelegramConnect()
    {
        if(unigramConnecting)return;unigramConnecting=true;
        try
        {
            if(unigramProcess!=null){if(unigramProcess.IsRunning)return;await DisconnectUnigram();}
            var credentials=new TelegramSecrets(TelegramDirectory).Load();
            if(credentials==null){telegramStatus.Text=TL("Сначала укажите api_id и api_hash в настройках.");if(!retryingTelegram)Settings();return;}
            if(!File.Exists(UnigramExecutable))throw new FileNotFoundException(T("Компонент Telegram не найден в папке программы. Нужен установщик с Unigram.","Компонент Telegram не знайдено в папці програми. Потрібен інсталятор з Unigram."));
            telegramClosing=false;telegramLifetime.Dispose();telegramLifetime=new();
            unigramDock=new NativeDockHost(IntPtr.Zero,0);unigramView.Content=unigramDock;
            await Dispatcher.InvokeAsync(()=>UpdateLayout(),DispatcherPriority.Loaded);
            if(unigramDock.Handle==IntPtr.Zero)throw new IOException("Панель Telegram ещё не готова. Повторите подключение.");
            telegramStatus.Text=T("Открываю Telegram…","Відкриваю Telegram…");var process=unigramProcess=new UnigramProcess();
            process.Material+=item=>Dispatcher.BeginInvoke(async()=>
            {
                if(!telegramClosing&&unigramProcess==process)await IncomingMaterial(item);
            });
            process.Video+=item=>Dispatcher.BeginInvoke(async()=>
            {
                if(!telegramClosing&&unigramProcess==process)await IncomingVideo(item);
            });
            process.Presentation+=item=>Dispatcher.BeginInvoke(async()=>
            {
                if(!telegramClosing&&unigramProcess==process)await IncomingPresentation(item);
            });
            process.Notice+=notice=>Dispatcher.BeginInvoke(()=>
            {
                if(!telegramClosing && unigramProcess==process)ReceiveChatNotice(notice);
            });
            process.Exited+=()=>Dispatcher.BeginInvoke(async()=>
            {
                if(!telegramClosing&&!unigramConnecting&&unigramProcess==process)
                {
                    bool retry=ServiceRunning&&telegram?.Ready==true;
                    await DisconnectUnigram();
                    if(retry&&ServiceRunning)ScheduleTelegramRetry();
                    unigramView.Content=UnigramEmptyState(T("Telegram закрыт. Переподключитесь в настройках.","Telegram закрито. Перепідключіться в налаштуваннях."));
                    telegramStatus.Text=T("Telegram отключён.","Telegram відключено.");
                }
            });
            string profile=Path.Combine(store.DirectoryPath,"Unigram");
#if DEBUG
            var fixture=Environment.GetEnvironmentVariable("SERVICECENTER_UNIGRAM_FIXTURE_ROOT");
            const string prefix="UnigramProbe-";
            if(Environment.GetEnvironmentVariable("SERVICECENTER_UNIGRAM_FIXTURE")=="1"&&fixture!=null&&Path.IsPathFullyQualified(fixture)&&Path.GetFileName(fixture).StartsWith(prefix,StringComparison.Ordinal)&&Guid.TryParseExact(Path.GetFileName(fixture)[prefix.Length..],"N",out _))profile=fixture;
#endif
            WriteTelegramMotion(profile);
            var handle=await process.Start(UnigramExecutable,profile,(message,token)=>
            {Dispatcher.BeginInvoke(()=>TelegramSongList(message.Text));return Task.CompletedTask;},telegramLifetime.Token,unigramDock.Handle);
            unigramDock.AdoptAttachedWindow(handle,process.ProcessId);
            unigramWire=new UnigramWire(process.Commands!,id=>state.TelegramSongChats.Contains(id));
            var session=telegram=new TelegramSession(unigramWire,TelegramDirectory,credentials,ownsAuthorization:false);
            session.Updated+=update=>Dispatcher.BeginInvoke(()=>
            {
                if(telegram!=session||telegramClosing)return;
                if(update["@type"]?.ToString()=="updateAuthorizationState")telegramStatus.Text=session.Ready?T("Telegram подключён.","Telegram підключено."):T("Выполните вход в Telegram в правой панели.","Увійдіть у Telegram у правій панелі.");
                else if(update["@type"]?.ToString()=="serviceCenterConnectionError")telegramStatus.Text=update["message"]?.ToString()??"";
            });session.Start();
        }
        catch(Exception error){await DisconnectUnigram();if(!telegramClosing){TelegramError(error);unigramView.Content=UnigramEmptyState(error.Message);}}
        finally{unigramConnecting=false;}
    }
    async Task DisconnectUnigram()
    {
        StopDelegation();ClearChatNotices();telegramLifetime.Cancel();telegramSongWork?.Cancel();unigramDock?.Dispose();unigramDock=null;
        var session=telegram;telegram=null;unigramWire=null;if(session!=null)await session.DisposeAsync();
        var process=unigramProcess;unigramProcess=null;if(process!=null)await process.DisposeAsync();
    }
    async Task StopTelegram(){telegramClosing=true;await DisconnectUnigram();}
    void TelegramSettings(StackPanel form)
    {
        form.Children.Add(Text(T("Telegram · встроенный Unigram","Telegram · вбудований Unigram")));
        form.Children.Add(Text(T("Получите api_id и api_hash на my.telegram.org → API development tools → Desktop. Эти данные сохраняются для текущего пользователя Windows. Номер, код и пароль вводятся в Telegram справа.","Отримайте api_id та api_hash на my.telegram.org → API development tools → Desktop. Ці дані зберігаються для поточного користувача Windows. Номер, код і пароль вводяться у Telegram праворуч."),true));
        var id=new TextBox{Margin=new Thickness(3)};var hash=new PasswordBox{Margin=new Thickness(3),Padding=new Thickness(5),Background=surface,Foreground=fg,BorderBrush=muted};
        try{var saved=new TelegramSecrets(TelegramDirectory).Load();if(saved!=null){id.Text=saved.ApiId.ToString();hash.ToolTip=TL("Ключ уже сохранён. Оставьте поле пустым, чтобы сохранить его.");}}catch(Exception error){form.Children.Add(Text(error.Message,true));}
        form.Children.Add(Text("api_id"));form.Children.Add(id);form.Children.Add(Text(TL("api_hash (оставьте пустым, если уже сохранён)")));form.Children.Add(hash);
        var auto=new CheckBox{Content=TL("Подключать Telegram при запуске"),IsChecked=state.TelegramAutoConnect,Margin=new Thickness(3)};form.Children.Add(auto);
        var notices=new CheckBox{Content=T("Беззвучные уведомления на экране оператора","Беззвучні сповіщення на екрані оператора"),IsChecked=state.TelegramNotifications,Margin=new Thickness(3)};
        notices.Click+=(_,_)=>{state.TelegramNotifications=notices.IsChecked==true;if(!state.TelegramNotifications)ClearChatNotices();Persist();};
        form.Children.Add(notices);
        form.Children.Add(Button(TL("Сохранить подключение"),()=>
        {
            try
            {
                if(!int.TryParse(id.Text,out int number))throw new ArgumentException(TL("api_id должен быть числом."));
                var secrets=new TelegramSecrets(TelegramDirectory);string value=hash.Password.Trim();if(value=="")value=secrets.Load()?.ApiHash??"";
                secrets.Save(number,value);hash.Clear();state.TelegramAutoConnect=auto.IsChecked==true;Persist();status.Text=T("Подключение сохранено. Нажмите «Подключить / переподключить» ниже.","Підключення збережено. Натисніть «Підключити / перепідключити» нижче.");
            }
            catch(Exception error){status.Text=error.Message;}
        }));
        form.Children.Add(Button(TL("Подключить / переподключить"),async()=>{ResetTelegramRetry();await DisconnectUnigram();await TelegramConnect();}));
        form.Children.Add(Button(TL("Группы и каналы для поиска песен…"),TelegramScopes));
        form.Children.Add(Text(T("Выход из аккаунта, чаты и уведомления настраиваются в меню Telegram справа.","Вихід з акаунта, чати та сповіщення налаштовуються в меню Telegram праворуч."),true));
    }
    void TelegramSendOriginals(ListBox list)
    {
        var paths=list.SelectedItems.OfType<Song>().Select(s=>s.Path).Where(File.Exists).Distinct(StringComparer.OrdinalIgnoreCase).ToArray();if(paths.Length>0)_=UnigramSendOriginals(paths);
    }
    async Task UnigramSendOriginals(string[] paths)
    {
        try
        {
            paths=paths.Where(path=>LibraryService.Supported(path)&&File.Exists(path)).Distinct(StringComparer.OrdinalIgnoreCase).ToArray();if(paths.Length==0)return;
            if(unigramProcess?.Commands==null||telegram?.Ready!=true)throw new InvalidOperationException(TL("Сначала войдите в Telegram."));
            if(!Layout.TelegramVisible)ToggleWorkspacePanel("telegram");
            if(assistantOpen)OpenAssistant(false);
            await unigramProcess.Commands.Send("sendOriginalFiles",new SendOriginalFiles(paths),telegramLifetime.Token);
            telegramStatus.Text=T("Выберите получателя и подтвердите отправку в Telegram справа.","Оберіть одержувача та підтвердьте надсилання в Telegram праворуч.");
        }
        catch(Exception error){TelegramError(error);}
    }
}
