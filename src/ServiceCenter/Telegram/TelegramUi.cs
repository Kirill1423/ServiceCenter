using System.Diagnostics;
using System.IO;
using System.Text.Json.Nodes;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using Microsoft.Win32;
using ServiceCenter.Telegram;
using static ServiceCenter.Telegram.TgJson;

namespace ServiceCenter;
public sealed partial class MainWindow
{
    string TL(string text)=>state.Language=="uk"?TelegramLanguage.Get(text):text;
    TelegramSession? telegram;
    readonly ListBox telegramChats=new(){MaxHeight=150},telegramMessages=new(){SelectionMode=SelectionMode.Single};
    readonly TextBox telegramChatQuery=new(){ToolTip="Найти чат"},telegramQuery=new(){ToolTip="Поиск сообщений в открытом чате"},telegramCompose=new(){AcceptsReturn=true,TextWrapping=TextWrapping.Wrap,MinHeight=55,MaxHeight=110,VerticalScrollBarVisibility=ScrollBarVisibility.Auto};
    readonly ContentControl telegramAuth=new(),telegramSponsor=new();
    readonly TextBlock telegramStatus=new(){TextWrapping=TextWrapping.Wrap,Margin=new Thickness(4)};
    readonly Dictionary<long,string> telegramDrafts=new();
    readonly List<TelegramMessage> telegramHistory=new();
    readonly HashSet<long> telegramViewed=new();
    readonly HashSet<(long,string)> telegramSending=new();
    readonly DispatcherTimer telegramReadTimer=new(){Interval=TimeSpan.FromMilliseconds(650)},telegramChatsTimer=new(){Interval=TimeSpan.FromMilliseconds(250)};
    CancellationTokenSource telegramLifetime=new(),telegramChatWork=new(),telegramListWork=new();CancellationTokenSource? telegramSongWork,telegramMediaWork;
    long telegramChat,telegramSearchNext;string telegramMessageQuery="";int telegramChatGeneration,telegramListGeneration;DateTime telegramLastTyping;
    bool telegramClosing,telegramLoading,telegramStartupAttempted;Window? telegramToast,telegramMediaWindow;TelegramMediaView? telegramMedia;
    string TelegramDirectory=>Path.Combine(store.DirectoryPath,"telegram");
    void InitLegacyTelegram()
    {
        telegramChats.DisplayMemberPath="Title";
        telegramMessages.PreviewMouseRightButtonDown+=(s,e)=>{if(e.OriginalSource is DependencyObject source&&ItemsControl.ContainerFromElement(telegramMessages,source) is ListBoxItem item){item.IsSelected=true;item.Focus();}};
        telegramChats.SelectionChanged+=(s,e)=>{if(telegramChats.SelectedItem is TelegramChat chat&&chat.Id!=telegramChat)_=TelegramOpenChat(chat.Id);};
        telegramChatQuery.TextChanged+=(s,e)=>RefreshTelegramChats();
        telegramMessages.SelectionChanged+=(s,e)=>ScheduleTelegramRead();
        telegramMessages.AddHandler(ScrollViewer.ScrollChangedEvent,new ScrollChangedEventHandler((s,e)=>ScheduleTelegramRead()));
        telegramMessages.MouseDoubleClick+=(s,e)=>{if(e.OriginalSource is DependencyObject source&&ItemsControl.ContainerFromElement(telegramMessages,source) is ListBoxItem&&telegramMessages.SelectedItem is TelegramMessage message&&message.FileId!=0){_=TelegramPreview(message);e.Handled=true;}};
        var menu=new ContextMenu();
        foreach(var entry in new (string,Action<TelegramMessage>)[]{("Открыть",m=>_=TelegramPreview(m)),("Песни из списка…",m=>TelegramSongList()),("В очередь",m=>_=TelegramQueue(m)),("Сохранить вложение…",m=>_=TelegramSaveFile(m)),("Переслать…",TelegramForward),("Скопировать текст",m=>Clipboard.SetText(m.Text)),("Повторить отправку",m=>_=TelegramSilent("resendMessages",("chat_id",m.ChatId),("message_ids",new[]{m.Id})))})
        {var item=new MenuItem{Header=TL(entry.Item1),Tag=entry.Item1};item.Click+=(s,e)=>{if(telegramMessages.SelectedItem is TelegramMessage message)entry.Item2(message);};menu.Items.Add(item);}
        telegramMessages.ContextMenu=menu;
        telegramCompose.TextChanged+=(s,e)=>
        {
            if(telegramChat==0)return;telegramDrafts[telegramChat]=telegramCompose.Text;
            if(telegram?.Ready==true&&telegramCompose.IsKeyboardFocusWithin&&DateTime.UtcNow-telegramLastTyping>TimeSpan.FromSeconds(5))
            {telegramLastTyping=DateTime.UtcNow;_=TelegramSilent("sendChatAction",("chat_id",telegramChat),("action",Call(telegramCompose.Text.Length==0?"chatActionCancel":"chatActionTyping")));}
        };
        telegramCompose.PreviewKeyDown+=(s,e)=>{if(e.Key==Key.Enter&&Keyboard.Modifiers==ModifierKeys.Control){e.Handled=true;_=TelegramSendText();}};
        telegramQuery.PreviewKeyDown+=(s,e)=>{if(e.Key==Key.Enter){e.Handled=true;_=TelegramSearchMessages();}};
        telegramReadTimer.Tick+=async(s,e)=>{telegramReadTimer.Stop();await TelegramReadVisible();};
        telegramChatsTimer.Tick+=(s,e)=>{telegramChatsTimer.Stop();RefreshTelegramChats();};
        Activated+=(s,e)=>{if(telegram?.Ready==true){_=TelegramOnline(true);ScheduleTelegramRead();}};
        Deactivated+=(s,e)=>{if(telegram?.Ready==true)_=TelegramOnline(false);};
        Loaded+=(s,e)=>{if(!telegramStartupAttempted){telegramStartupAttempted=true;if(state.TelegramAutoConnect)_=TelegramConnect();}};
        Closed+=(s,e)=>{telegramToast?.Close();telegramMedia?.Dispose();};
    }
    async Task TelegramSilent(string type,params(string,object?)[] fields)
    {try{if(telegram?.Ready==true)await telegram.Request(type,telegramLifetime.Token,fields);}catch(OperationCanceledException){}catch(Exception ex){if(!telegramClosing)telegramStatus.Text=ex.Message;}}
    Task TelegramOnline(bool online)=>TelegramSilent("setOption",("name","online"),("value",Call("optionValueBoolean",("value",online))));
    bool HandleTelegramInput(KeyEventArgs e)
    {
        for(DependencyObject? node=e.OriginalSource as DependencyObject;node!=null;node=node is Visual?VisualTreeHelper.GetParent(node):LogicalTreeHelper.GetParent(node))
            if(node is FrameworkElement{Tag:"TelegramPane"})return true;
        return false;
    }
    void TelegramError(Exception ex){if(ex is OperationCanceledException||telegramClosing)return;telegramStatus.Text=ex.Message;ReportError(T("Операция Telegram не выполнена","Операцію Telegram не виконано"),ex);}
    async Task LegacyTelegramConnect()
    {
        if(telegram!=null)return;
        try
        {
            var credentials=new TelegramSecrets(TelegramDirectory).Load();
            if(credentials==null){telegramStatus.Text=TL("Сначала укажите api_id и api_hash в настройках.");Settings();return;}
            telegramLifetime.Dispose();telegramLifetime=new();
            var session=new TelegramSession(new TelegramWire(),TelegramDirectory,credentials);telegram=session;
            session.Updated+=update=>Dispatcher.BeginInvoke(()=>{if(telegram==session&&!telegramClosing)TelegramUpdate(update);});
            session.Failed+=message=>Dispatcher.BeginInvoke(()=>{if(telegram==session)telegramStatus.Text=message;});
            session.Start();RefreshTelegramAuthorization();telegramStatus.Text=TL("Подключение…");
        }
        catch(Exception ex){var failed=telegram;telegram=null;if(failed!=null)await failed.DisposeAsync();TelegramError(ex);}
    }
    async Task StopLegacyTelegram()
    {
        telegramClosing=true;telegramLifetime.Cancel();telegramChatWork.Cancel();telegramListWork.Cancel();telegramSongWork?.Cancel();telegramMediaWork?.Cancel();telegramReadTimer.Stop();telegramChatsTimer.Stop();telegramMedia?.Dispose();
        var session=telegram;telegram=null;if(session!=null)await session.DisposeAsync();
    }
    UIElement LegacyTelegramPane()
    {
        telegramChatQuery.ToolTip=TL("Найти чат");telegramQuery.ToolTip=TL("Поиск сообщений в открытом чате");
        foreach(var item in telegramMessages.ContextMenu.Items.OfType<MenuItem>())if(item.Tag is string label)item.Header=TL(label);
        foreach(var element in new FrameworkElement[]{telegramAuth,telegramChats,telegramChatQuery,telegramMessages,telegramQuery,telegramCompose,telegramStatus,telegramSponsor})Detach(element);
        var panel=new DockPanel{Margin=new Thickness(7),Tag="TelegramPane"};
        var head=new WrapPanel();head.Children.Add(Text("TELEGRAM"));head.Children.Add(Button(TL("Настройки"),Settings));head.Children.Add(Button(TL("Подключить"),()=>_=TelegramConnect()));DockPanel.SetDock(head,Dock.Top);panel.Children.Add(head);
        DockPanel.SetDock(telegramAuth,Dock.Top);panel.Children.Add(telegramAuth);
        var chatSearch=new DockPanel();var load=Button(TL("Найти"),()=>_=TelegramFindChats());DockPanel.SetDock(load,Dock.Right);chatSearch.Children.Add(load);chatSearch.Children.Add(telegramChatQuery);DockPanel.SetDock(chatSearch,Dock.Top);panel.Children.Add(chatSearch);
        DockPanel.SetDock(telegramChats,Dock.Top);panel.Children.Add(telegramChats);
        var msgSearch=new DockPanel();var search=Button("⌕",()=>_=TelegramSearchMessages());DockPanel.SetDock(search,Dock.Right);msgSearch.Children.Add(search);msgSearch.Children.Add(telegramQuery);DockPanel.SetDock(msgSearch,Dock.Top);panel.Children.Add(msgSearch);
        var footer=new StackPanel();footer.Children.Add(telegramStatus);footer.Children.Add(telegramCompose);
        var send=new WrapPanel();send.Children.Add(Button(TL("Отправить"),()=>_=TelegramSendText()));send.Children.Add(Button(TL("Файл…"),()=>_=TelegramSendFiles()));send.Children.Add(Button("☺ GIF",TelegramStickerPicker));send.Children.Add(Button(TL("Ещё чаты"),()=>_=TelegramLoadMoreChats()));footer.Children.Add(send);
        var actions=new WrapPanel();actions.Children.Add(Button(TL("Ранее / ещё"),()=>_=TelegramMoreMessages()));actions.Children.Add(Button(TL("Песни из списка…"),()=>TelegramSongList()));footer.Children.Add(actions);
        var media=new WrapPanel();media.Children.Add(Button(TL("Открыть"),()=>{if(telegramMessages.SelectedItem is TelegramMessage message)_=TelegramPreview(message);}));media.Children.Add(Button(TL("В очередь"),()=>{if(telegramMessages.SelectedItem is TelegramMessage message)_=TelegramQueue(message);}));media.Children.Add(Button(TL("Сохранить…"),()=>{if(telegramMessages.SelectedItem is TelegramMessage message)_=TelegramSaveFile(message);}));media.Children.Add(Button(TL("Переслать…"),()=>{if(telegramMessages.SelectedItem is TelegramMessage message)TelegramForward(message);}));footer.Children.Add(media);
        DockPanel.SetDock(footer,Dock.Bottom);panel.Children.Add(footer);DockPanel.SetDock(telegramSponsor,Dock.Bottom);panel.Children.Add(telegramSponsor);
        var style=new Style(typeof(ListBoxItem));style.Setters.Add(new Setter(Control.HorizontalContentAlignmentProperty,HorizontalAlignment.Stretch));style.Setters.Add(new Setter(Control.ForegroundProperty,fg));
        var trigger=new Trigger{Property=ListBoxItem.IsSelectedProperty,Value=true};trigger.Setters.Add(new Setter(Control.BackgroundProperty,bg));style.Triggers.Add(trigger);telegramMessages.ItemContainerStyle=style;
        var text=new FrameworkElementFactory(typeof(TextBlock));text.SetValue(TextBlock.TextWrappingProperty,TextWrapping.Wrap);text.SetValue(FrameworkElement.MarginProperty,new Thickness(4,7,4,7));text.SetBinding(TextBlock.TextProperty,new System.Windows.Data.Binding{Converter=new TelegramMessageConverter(telegram,state.Language=="uk")});telegramMessages.ItemTemplate=new DataTemplate{VisualTree=text};
        panel.Children.Add(telegramMessages);RefreshTelegramAuthorization();RefreshTelegramChats();RefreshTelegramMessages();return panel;
    }
    void RefreshTelegramAuthorization()
    {
        if(telegram?.Ready==true){telegramAuth.Content=null;telegramCompose.IsEnabled=true;return;}
        telegramCompose.IsEnabled=false;
        string auth=telegram?.Authorization.Type()??"disconnected";
        if(auth=="disconnected"){telegramAuth.Content=Text(TL("Используется Telegram API. Войдите через настройки."),true);return;}
        string label=auth switch
        {
            "authorizationStateWaitPhoneNumber"=>TL("Номер телефона с кодом страны"),
            "authorizationStateWaitCode"=>TL("Код входа из Telegram (или способом, указанным Telegram)"),
            "authorizationStateWaitPassword"=>TL("Пароль двухэтапной проверки"),
            "authorizationStateWaitEmailAddress"=>TL("Адрес электронной почты"),
            "authorizationStateWaitEmailCode"=>TL("Код из электронной почты"),
            "authorizationStateWaitOtherDeviceConfirmation"=>TL("Подтвердите вход на другом устройстве"),
            "authorizationStateWaitRegistration"=>TL("Сначала зарегистрируйте аккаунт в официальном Telegram."),
            "authorizationStateWaitPremiumPurchase"=>TL("Telegram требует дополнительное подтверждение. Выполните вход в официальном приложении."),
            "authorizationStateClosed"=>TL("Соединение закрыто. Нажмите «Переподключить» в настройках."),
            _=>TL("Подключение Telegram…")
        };
        var box=new TextBox{Margin=new Thickness(3)};var password=new PasswordBox{Margin=new Thickness(3),Padding=new Thickness(5),Background=surface,Foreground=fg,BorderBrush=muted};
        var form=new StackPanel();form.Children.Add(Text(label));
        if(auth=="authorizationStateWaitOtherDeviceConfirmation")form.Children.Add(Text(telegram?.Authorization.Str("link")??"",true));
        if(auth is "authorizationStateWaitPhoneNumber" or "authorizationStateWaitCode" or "authorizationStateWaitPassword" or "authorizationStateWaitEmailAddress" or "authorizationStateWaitEmailCode")
        {
            form.Children.Add(auth=="authorizationStateWaitPassword"?password:box);
            var submit=Button(TL("Продолжить"),()=>_=TelegramAuthorize(auth,auth=="authorizationStateWaitPassword"?password.Password:box.Text));
            password.KeyDown+=(s,e)=>{if(e.Key==Key.Enter){submit.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));e.Handled=true;}};
            box.KeyDown+=(s,e)=>{if(e.Key==Key.Enter){submit.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));e.Handled=true;}};
            form.Children.Add(submit);
        }
        telegramAuth.Content=form;
    }
    async Task TelegramAuthorize(string auth,string value)
    {
        var session=telegram;if(session==null||auth!=session.Authorization.Type()||string.IsNullOrWhiteSpace(value))return;
        try
        {
            telegramStatus.Text=TL("Проверка…");
            await (auth switch
            {
                "authorizationStateWaitPhoneNumber"=>session.Request("setAuthenticationPhoneNumber",telegramLifetime.Token,("phone_number",value)),
                "authorizationStateWaitCode"=>session.Request("checkAuthenticationCode",telegramLifetime.Token,("code",value)),
                "authorizationStateWaitPassword"=>session.Request("checkAuthenticationPassword",telegramLifetime.Token,("password",value)),
                "authorizationStateWaitEmailAddress"=>session.Request("setAuthenticationEmailAddress",telegramLifetime.Token,("email_address",value)),
                _=>session.Request("checkAuthenticationEmailCode",telegramLifetime.Token,("code",Call("emailAddressAuthenticationCode",("code",value))))
            });
            telegramStatus.Text="";
        }catch(Exception ex){TelegramError(ex);}
    }
    void TelegramUpdate(JsonObject node)
    {
        switch(node.Type())
        {
            case "updateAuthorizationState":
                RefreshTelegramAuthorization();
                if(telegram?.Ready==true){telegramStatus.Text=TL("Выберите чат");_=TelegramLoadMoreChats();_=TelegramOnline(IsActive);}
                else if(node["authorization_state"].Type() is "authorizationStateLoggingOut" or "authorizationStateClosed")
                {telegramChat=0;telegramHistory.Clear();telegramDrafts.Clear();telegramCompose.Clear();telegramMessages.ItemsSource=null;telegramChats.ItemsSource=null;telegramSponsor.Content=null;telegramMedia?.Dispose();}
                break;
            case "updateNewChat":case "updateChatTitle":case "updateChatPosition":case "updateChatReadInbox":case "updateChatLastMessage":telegramChatsTimer.Stop();telegramChatsTimer.Start();break;
            case "updateChatReadOutbox":if(node.Num("chat_id")==telegramChat)RefreshTelegramMessages();break;
            case "updateNewMessage":case "updateMessageSendSucceeded":case "updateMessageSendFailed":
                var message=TelegramMessage.Read(node["message"]!);
                if(message.ChatId==telegramChat&&(telegramMessageQuery==""||message.Summary.Contains(telegramMessageQuery,StringComparison.CurrentCultureIgnoreCase)))
                {
                    long old=node.Num("old_message_id");telegramHistory.RemoveAll(m=>m.Id==message.Id||m.Id==old);telegramHistory.Add(message);RefreshTelegramMessages();
                    if(node.Type()=="updateMessageSendFailed")telegramStatus.Text=TL("Сообщение не отправлено: ")+(node["error"].Num("code")==406?TL("Запрос отклонён"):node["error"].Str("message"));
                }
                break;
            case "updateMessageContent":
                if(node.Num("chat_id")==telegramChat){long id=node.Num("message_id");telegramHistory.RemoveAll(m=>m.Id==id);_=TelegramRefreshMessage(telegramChat,id);}
                telegramMediaWork?.Cancel();telegramMediaWindow?.Close();telegramMedia?.Dispose();break;
            case "updateDeleteMessages":
                var ids=node.Rows("message_ids").Select(n=>long.Parse(n.ToString())).ToHashSet();if(node.Num("chat_id")==telegramChat){telegramHistory.RemoveAll(m=>ids.Contains(m.Id));RefreshTelegramMessages();}telegramMediaWork?.Cancel();telegramMediaWindow?.Close();telegramMedia?.Dispose();break;
            case "updateChatAction":if(node.Num("chat_id")==telegramChat)telegramStatus.Text=node["action"].Type()=="chatActionTyping"?TL("Печатает…"):"";break;
            case "updateNotificationGroup":TelegramNotify(node);break;
            case "updateConnectionState":telegramStatus.Text=node["state"].Type() switch{"connectionStateReady"=>TL("Подключено"),"connectionStateWaitingForNetwork"=>TL("Нет сети"),"connectionStateConnecting"=>TL("Соединение…"),_=>TL("Синхронизация…")};break;
        }
    }
    async Task TelegramRefreshMessage(long chat,long id)
    {
        try{if(telegram==null)return;var result=await telegram.Request("getMessage",telegramChatWork.Token,("chat_id",chat),("message_id",id));if(chat==telegramChat){telegramHistory.RemoveAll(m=>m.Id==id);var message=TelegramMessage.Read(result);if(telegramMessageQuery==""||message.Summary.Contains(telegramMessageQuery,StringComparison.CurrentCultureIgnoreCase))telegramHistory.Add(message);RefreshTelegramMessages();}}catch(Exception ex){TelegramError(ex);}
    }
    void RefreshTelegramChats()
    {
        if(telegram==null)return;long selected=telegramChat;
        telegramChats.ItemsSource=telegram.Chats.Values.Where(c=>c.Title.Contains(telegramChatQuery.Text,StringComparison.CurrentCultureIgnoreCase)).OrderByDescending(c=>c.Order).ThenBy(c=>c.Title).ToArray();
        telegramChats.SelectedItem=telegramChats.Items.Cast<TelegramChat>().FirstOrDefault(c=>c.Id==selected);
    }
    async Task TelegramFindChats()
    {
        var session=telegram;if(session?.Ready!=true)return;
        try
        {
            var found=await session.Request("searchChats",telegramLifetime.Token,("query",telegramChatQuery.Text.Trim()),("limit",100));
            foreach(var id in found.Rows("chat_ids").Select(n=>long.Parse(n.ToString())))
                if(!session.Chats.ContainsKey(id)){var chat=await session.Request("getChat",telegramLifetime.Token,("chat_id",id));session.Chats[id]=TelegramChat.Read(chat);}
            RefreshTelegramChats();
        }catch(Exception ex){TelegramError(ex);}
    }
    async Task TelegramLoadMoreChats(){try{if(telegram?.Ready==true){await telegram.LoadChats(telegramLifetime.Token);RefreshTelegramChats();}}catch(Exception ex){TelegramError(ex);}}
    async Task TelegramOpenChat(long id)
    {
        var session=telegram;if(session?.Ready!=true)return;
        if(telegramChat!=0){telegramDrafts[telegramChat]=telegramCompose.Text;_=TelegramSilent("closeChat",("chat_id",telegramChat));}
        telegramChatWork.Cancel();telegramChatWork.Dispose();telegramChatWork=new();telegramListWork.Cancel();telegramListWork.Dispose();telegramListWork=new();++telegramListGeneration;telegramLoading=false;int generation=++telegramChatGeneration;var token=telegramChatWork.Token;
        telegramChat=id;telegramHistory.Clear();telegramViewed.Clear();telegramMessageQuery="";telegramQuery.Clear();telegramSearchNext=0;telegramMessages.ItemsSource=null;telegramSponsor.Content=null;
        telegramCompose.Text=telegramDrafts.GetValueOrDefault(id,"");telegramStatus.Text=TL("Загрузка сообщений…");
        try
        {
            await session.Request("openChat",token,("chat_id",id));var history=await session.History(id,0,token);if(generation!=telegramChatGeneration)return;
            telegramHistory.AddRange(history);RefreshTelegramMessages();if(telegramMessages.Items.Count>0)telegramMessages.ScrollIntoView(telegramMessages.Items[^1]);
            telegramStatus.Text=session.Chats.GetValueOrDefault(id)?.Title??TL("Чат");_=TelegramSponsored(id,generation,token);
        }catch(Exception ex){if(generation==telegramChatGeneration)TelegramError(ex);}
    }
    void RefreshTelegramMessages()
    {
        long? selected=(telegramMessages.SelectedItem as TelegramMessage)?.Id;
        telegramMessages.ItemsSource=telegramHistory.OrderBy(m=>m.Date).ThenBy(m=>m.Id).ToArray();
        if(selected.HasValue)telegramMessages.SelectedItem=telegramMessages.Items.Cast<TelegramMessage>().FirstOrDefault(m=>m.Id==selected);ScheduleTelegramRead();
    }
    async Task TelegramSearchMessages()
    {
        if(telegram?.Ready!=true||telegramChat==0)return;
        if(string.IsNullOrWhiteSpace(telegramQuery.Text)){await TelegramOpenChat(telegramChat);return;}
        telegramListWork.Cancel();telegramListWork.Dispose();telegramListWork=new();++telegramListGeneration;telegramLoading=false;telegramMessageQuery=telegramQuery.Text.Trim();telegramSearchNext=0;await TelegramMoreMessages(true);
    }
    async Task TelegramMoreMessages(bool reset=false)
    {
        var session=telegram;long chat=telegramChat;int generation=telegramChatGeneration,listGeneration=telegramListGeneration;string query=telegramMessageQuery;var token=telegramListWork.Token;if(session?.Ready!=true||chat==0||telegramLoading)return;
        if(!reset&&telegramMessageQuery!=""&&telegramSearchNext==0){telegramStatus.Text=TL("Результаты закончились");return;}
        telegramLoading=true;
        try
        {
            IReadOnlyList<TelegramMessage> messages;
            if(query!=""){var result=await session.Search(chat,query,telegramSearchNext,false,token);messages=result.Messages;if(generation==telegramChatGeneration&&listGeneration==telegramListGeneration)telegramSearchNext=result.Next;}
            else messages=await session.History(chat,telegramHistory.Select(m=>m.Id).DefaultIfEmpty().Min(),token);
            if(generation!=telegramChatGeneration||listGeneration!=telegramListGeneration)return;if(reset)telegramHistory.Clear();
            foreach(var message in messages)if(telegramHistory.All(m=>m.Id!=message.Id))telegramHistory.Add(message);
            RefreshTelegramMessages();telegramStatus.Text=messages.Count==0?TL("Совпадений нет"):TL("Сообщений: ")+telegramHistory.Count;
        }catch(Exception ex){if(generation==telegramChatGeneration&&listGeneration==telegramListGeneration)TelegramError(ex);}finally{if(listGeneration==telegramListGeneration)telegramLoading=false;}
    }
    void ScheduleTelegramRead(){telegramReadTimer.Stop();telegramReadTimer.Start();}
    async Task TelegramReadVisible()
    {
        if(!IsActive||WindowState==WindowState.Minimized||telegram?.Ready!=true||telegramChat==0||!telegramMessages.IsVisible)return;
        var visible=new List<long>();
        for(int i=0;i<telegramMessages.Items.Count;i++)
        {
            if(telegramMessages.ItemContainerGenerator.ContainerFromIndex(i) is not ListBoxItem item||!item.IsVisible)continue;
            var bounds=item.TransformToAncestor(telegramMessages).TransformBounds(new Rect(item.RenderSize));
            if(bounds.Bottom>0&&bounds.Top<telegramMessages.ActualHeight&&telegramMessages.Items[i] is TelegramMessage message&&!telegramViewed.Contains(message.Id))visible.Add(message.Id);
        }
        if(visible.Count==0)return;long chat=telegramChat;
        try{await telegram.Request("viewMessages",telegramChatWork.Token,("chat_id",chat),("message_ids",visible),("source",Call(telegramMessageQuery==""?"messageSourceChatHistory":"messageSourceSearch")),("force_read",false));if(chat==telegramChat)foreach(long id in visible)telegramViewed.Add(id);}catch(Exception ex){TelegramError(ex);}
    }
    async Task TelegramSendText()
    {
        var session=telegram;long chat=telegramChat;string text=telegramCompose.Text.Trim();if(session?.Ready!=true||chat==0||text=="")return;
        if(text.Length>4096){telegramStatus.Text=TL("Сообщение длиннее 4096 символов.");return;}
        if(!telegramSending.Add((chat,text)))return;
        try{var result=await session.SendText(chat,text,telegramLifetime.Token);if(telegramDrafts.GetValueOrDefault(chat)?.Trim()==text)telegramDrafts[chat]="";if(chat==telegramChat){if(telegramCompose.Text.Trim()==text)telegramCompose.Clear();telegramHistory.RemoveAll(m=>m.Id==result.Num("id"));telegramHistory.Add(TelegramMessage.Read(result));RefreshTelegramMessages();telegramStatus.Text=TL("Отправка…");}}catch(Exception ex){TelegramError(ex);}finally{telegramSending.Remove((chat,text));}
    }
    async Task TelegramSendFiles()
    {
        var session=telegram;long chat=telegramChat;if(session?.Ready!=true||chat==0)return;
        var dialog=new OpenFileDialog{Title=TL("Отправить файлы в «")+session.Chats.GetValueOrDefault(chat)?.Title+"»",Multiselect=true};if(dialog.ShowDialog(this)!=true)return;
        foreach(string file in dialog.FileNames)try{await session.SendFile(chat,file,false,telegramLifetime.Token);telegramStatus.Text=TL("Файл передан в отправку: ")+Path.GetFileName(file);}catch(Exception ex){TelegramError(ex);break;}
    }
    sealed record TelegramStickerChoice(int FileId,string Name,bool Animation,string Emoji)
    {
        public override string ToString()=>Name;
    }
    async void TelegramStickerPicker()
    {
        var session=telegram;long chat=telegramChat;if(session?.Ready!=true||chat==0){telegramStatus.Text=TL("Выберите чат.");return;}
        var dock=new DockPanel{Margin=new Thickness(12)};var top=new StackPanel();top.Children.Add(Text(TL("Отправить в «")+session.Chats.GetValueOrDefault(chat)?.Title+"»"));
        var sets=new ComboBox{Margin=new Thickness(3),DisplayMemberPath="Key"};top.Children.Add(sets);var notice=Text(TL("Выберите стикер или GIF. Перед отправкой можно открыть предпросмотр."),true);top.Children.Add(notice);DockPanel.SetDock(top,Dock.Top);dock.Children.Add(top);
        var list=new ListBox();var footer=new WrapPanel();DockPanel.SetDock(footer,Dock.Bottom);dock.Children.Add(footer);dock.Children.Add(list);var life=CancellationTokenSource.CreateLinkedTokenSource(telegramLifetime.Token);var token=life.Token;int generation=0;Window? dialog=null;
        async Task Load()
        {
            if(sets.SelectedItem is not KeyValuePair<string,long> selected)return;int request=++generation;
            try
            {
                notice.Text=TL("Загрузка…");JsonObject result=selected.Value switch
                {
                    -1=>await session.Request("getSavedAnimations",token),
                    0=>await session.Request("getRecentStickers",token,("is_attached",false)),
                    _=>await session.Request("getStickerSet",token,("set_id",selected.Value))
                };
                if(request!=generation||token.IsCancellationRequested)return;
                list.ItemsSource=selected.Value==-1?result.Rows("animations").Select(n=>new TelegramStickerChoice((int)n["animation"].Num("id"),n.Str("file_name")==""?"GIF · "+n.Num("duration")+TL(" с"):n.Str("file_name"),true,"")).ToArray():result.Rows("stickers").Select((n,i)=>new TelegramStickerChoice((int)n["sticker"].Num("id"),n.Str("emoji")+TL(" · стикер ")+(i+1)+" · "+n["format"].Type().Replace("stickerFormat",""),false,n.Str("emoji"))).ToArray();
                notice.Text=list.Items.Count==0?TL("Список пуст. Можно отправить свой файл кнопкой «Файл…»."):TL("Выберите элемент, затем нажмите «Отправить».");
            }catch(Exception ex){if(ex is not OperationCanceledException)notice.Text=ex.Message;}
        }
        sets.SelectionChanged+=(s,e)=>_=Load();
        footer.Children.Add(Button(TL("Предпросмотр"),async()=>
        {
            if(list.SelectedItem is not TelegramStickerChoice choice)return;
            try
            {
                var file=await session.Request("getFile",token,("file_id",choice.FileId));string extension=Path.GetExtension(file["local"].Str("path"));
                if(extension=="")extension=choice.Animation?".mp4":choice.Name.EndsWith("Tgs")?".tgs":choice.Name.EndsWith("Webm")?".webm":".webp";
                var message=new TelegramMessage(chat,0,"","messageSticker",TL("Стикер")+extension,choice.FileId,false,false,DateTime.Now,0,"");string path=await session.Download(message,false,token);if(token.IsCancellationRequested)return;
                using var view=new TelegramMediaView(path,message.Name,Path.Combine(TelegramDirectory,"media"),TL);TelegramDialog(TL("Предпросмотр"),view,600,550).ShowDialog();
            }catch(Exception ex){if(ex is not OperationCanceledException)notice.Text=ex.Message;}
        }));
        footer.Children.Add(Button(TL("Отправить"),async()=>
        {
            if(list.SelectedItem is not TelegramStickerChoice choice)return;
            try
            {
                footer.IsEnabled=false;var file=Call("inputFileId",("id",choice.FileId));
                var content=choice.Animation?Call("inputMessageAnimation",("animation",Call("inputAnimation",("animation",file)))):Call("inputMessageSticker",("sticker",Call("inputSticker",("sticker",file))),("emoji",choice.Emoji));
                await session.Request("sendMessage",token,("chat_id",chat),("input_message_content",content));dialog?.Close();
            }catch(Exception ex){if(ex is not OperationCanceledException)notice.Text=ex.Message;}finally{footer.IsEnabled=true;}
        }));
        dialog=TelegramDialog(TL("Стикеры и GIF"),dock,600,650);dialog.Closed+=(s,e)=>{life.Cancel();life.Dispose();};dialog.Show();
        try
        {
            var installed=await session.Request("getInstalledStickerSets",token,("sticker_type",Call("stickerTypeRegular")));
            sets.ItemsSource=new[]{new KeyValuePair<string,long>(TL("Недавние стикеры"),0),new KeyValuePair<string,long>(TL("Сохранённые GIF"),-1)}.Concat(installed.Rows("sets").Select(n=>new KeyValuePair<string,long>(n.Str("title"),n.Num("id")))).ToArray();sets.SelectedIndex=0;
        }catch(Exception ex){if(ex is not OperationCanceledException)notice.Text=ex.Message;}
    }
    Window TelegramDialog(string title,UIElement content,int width=700,int height=600)=>AppDialogs.Create(this,title,content,width,height);
    void TelegramChooseRecipient(string action,Func<long,Task> send)
    {
        if(telegram?.Ready!=true){telegramStatus.Text=TL("Сначала войдите в Telegram.");return;}
        var query=new TextBox();var list=new ListBox{DisplayMemberPath="Title"};var dock=new DockPanel{Margin=new Thickness(12)};
        var top=Stack(Text(action),query);DockPanel.SetDock(top,Dock.Top);dock.Children.Add(top);var footer=new StackPanel();DockPanel.SetDock(footer,Dock.Bottom);dock.Children.Add(footer);dock.Children.Add(list);
        Window? dialog=null;var submit=Button(TL("Отправить выбранному получателю"),async()=>{if(list.SelectedItem is not TelegramChat chat)return;try{footer.IsEnabled=false;await send(chat.Id);telegramStatus.Text=TL("Передано в отправку: ")+chat.Title;dialog?.Close();}catch(Exception ex){TelegramError(ex);footer.IsEnabled=true;AppDialogs.Error(dialog!,"Telegram",ex,state.Language=="uk");}});footer.Children.Add(submit);
        void Refresh()=>list.ItemsSource=telegram?.Chats.Values.Where(c=>c.Title.Contains(query.Text,StringComparison.CurrentCultureIgnoreCase)).OrderByDescending(c=>c.Order).ToArray();query.TextChanged+=(s,e)=>Refresh();Refresh();dialog=TelegramDialog(TL("Получатель Telegram"),dock,550,600);dialog.ShowDialog();
    }
    void TelegramForward(TelegramMessage message)=>TelegramChooseRecipient(TL("Переслать выбранное сообщение"),async chat=>{if(telegram!=null)await telegram.Forward(message,chat,telegramLifetime.Token);});
    void LegacyTelegramSendOriginals(ListBox list)
    {
        var paths=list.SelectedItems.OfType<Song>().Select(s=>s.Path).Where(File.Exists).Distinct(StringComparer.OrdinalIgnoreCase).ToArray();if(paths.Length==0)return;
        TelegramChooseRecipient(TL($"Отправить исходные файлы: {paths.Length}"),async chat=>{if(telegram==null)return;foreach(string path in paths)await telegram.SendFile(chat,path,true,telegramLifetime.Token);});
    }
    async Task TelegramQueue(TelegramMessage message)
    {
        if(telegram==null)return;
        try{telegramStatus.Text=TL("Загрузка презентации…");string path=await telegram.ImportPresentation(message,telegramLifetime.Token);state.SongQueue.Add(path);RefreshQueue();Persist();telegramStatus.Text=TL("Презентация добавлена в очередь");}catch(Exception ex){TelegramError(ex);}
    }
    async Task TelegramSaveFile(TelegramMessage message)
    {
        var session=telegram;if(session==null)return;
        var dialog=new SaveFileDialog{FileName=Path.GetFileName(message.Name),Title=TL("Сохранить вложение")};if(dialog.ShowDialog(this)!=true)return;
        try{string path=await session.Download(message,true,telegramLifetime.Token);if(!Path.GetFullPath(path).Equals(Path.GetFullPath(dialog.FileName),StringComparison.OrdinalIgnoreCase))File.Copy(path,dialog.FileName,true);telegramStatus.Text=TL("Файл сохранён");}catch(Exception ex){TelegramError(ex);}
    }
    async Task TelegramPreview(TelegramMessage message)
    {
        var session=telegram;if(session==null)return;
        telegramMediaWork?.Cancel();telegramMediaWork?.Dispose();telegramMediaWork=CancellationTokenSource.CreateLinkedTokenSource(telegramLifetime.Token);var token=telegramMediaWork.Token;
        try
        {
            if(message.Presentation){string path=await session.ImportPresentation(message,token);token.ThrowIfCancellationRequested();OpenPresenter(path);return;}
            if(message.FileId==0){var text=new TextBox{Text=message.Text,IsReadOnly=true,TextWrapping=TextWrapping.Wrap,VerticalScrollBarVisibility=ScrollBarVisibility.Auto};telegramMediaWindow?.Close();telegramMediaWindow=TelegramDialog(TL("Сообщение"),text);telegramMediaWindow.ShowDialog();return;}
            telegramStatus.Text=TL("Загрузка вложения…");string file=await session.Download(message,false,token);token.ThrowIfCancellationRequested();
            // A view is owned by the operator window and never sent to the projector.
            telegramMediaWindow?.Close();telegramMedia?.Dispose();telegramMedia=new TelegramMediaView(file,message.Name,Path.Combine(TelegramDirectory,"media"),TL);
            var view=telegramMedia;var dialog=TelegramDialog(message.Name,view,800,650);telegramMediaWindow=dialog;dialog.Closed+=(s,e)=>{view.Dispose();if(telegramMediaWindow==dialog)telegramMediaWindow=null;};dialog.Show();telegramStatus.Text="";
        }catch(Exception ex){TelegramError(ex);}
    }
    async Task TelegramSponsored(long chat,int generation,CancellationToken token)
    {
        var session=telegram;if(session==null)return;
        try
        {
            var result=await session.Request("getChatSponsoredMessages",token,("chat_id",chat));if(generation!=telegramChatGeneration)return;
            var first=result.Rows("messages").FirstOrDefault();if(first==null){telegramSponsor.Content=null;return;}
            var body=Stack(Text(TL("Реклама · ")+first.Str("title")),Text(first["content"]?["text"].Str("text")??""),Text(first.Str("additional_info"),true));
            body.Children.Add(Button(first.Str("button_text"),async()=>{try{await session.Request("clickChatSponsoredMessage",telegramLifetime.Token,("chat_id",chat),("message_id",first.Num("message_id")),("is_media_click",false),("from_fullscreen",false));TelegramOpenLink(first["sponsor"].Str("url"));}catch(Exception ex){TelegramError(ex);}}));
            var viewer=new ScrollViewer{Content=body,MaxHeight=160,VerticalScrollBarVisibility=ScrollBarVisibility.Auto};bool seen=false;
            async void Viewed(object? s,EventArgs e)
            {
                if(seen||!IsActive||!viewer.IsVisible||viewer.ScrollableHeight>viewer.VerticalOffset+.5)return;seen=true;
                try{await session.Request("viewMessages",token,("chat_id",chat),("message_ids",new[]{first.Num("message_id")}),("source",Call("messageSourceChatHistory")),("force_read",false));}catch(Exception ex){TelegramError(ex);}
            }
            viewer.Loaded+=Viewed;viewer.ScrollChanged+=(s,e)=>Viewed(s,e);telegramSponsor.Content=viewer;
        }catch(TelegramException ex)when(ex.Code==400){}catch(Exception ex){if(generation==telegramChatGeneration)TelegramError(ex);}
    }
    static void TelegramOpenLink(string link){if(Uri.TryCreate(link,UriKind.Absolute,out var uri)&&uri.Scheme is "https" or "http" or "tg")Process.Start(new ProcessStartInfo(link){UseShellExecute=true});}
    void TelegramNotify(JsonObject update)
    {
        if(!state.TelegramNotifications||IsActive||telegramClosing)return;
        var notification=update.Rows("added_notifications").LastOrDefault(n=>n["type"].Type()=="notificationTypeNewMessage");if(notification==null)return;
        string title=telegram?.Chats.GetValueOrDefault(update.Num("chat_id"))?.Title??"Telegram";
        string text=notification["type"].Flag("show_preview")?TelegramMessage.Read(notification["type"]!["message"]!).Summary:TL("Новое сообщение");
        telegramToast?.Close();var toast=new Window{Owner=this,ShowActivated=false,ShowInTaskbar=false,WindowStyle=WindowStyle.None,ResizeMode=ResizeMode.NoResize,Width=330,Height=130,Background=surface,Foreground=fg,Content=Stack(Text(title),Text(text.Length>140?text[..140]+"…":text))};
        // Owner coordinates keep private notifications on the operator's monitor.
        toast.Left=Left+Math.Max(0,ActualWidth-toast.Width-25);toast.Top=Top+55;telegramToast=toast;toast.MouseLeftButtonDown+=(s,e)=>{toast.Close();Activate();};toast.Show();
        var timer=new DispatcherTimer{Interval=TimeSpan.FromSeconds(5)};timer.Tick+=(s,e)=>{timer.Stop();toast.Close();};toast.Closed+=(s,e)=>timer.Stop();timer.Start();
    }
    void LegacyTelegramSettings(StackPanel form)
    {
        form.Children.Add(Text(TL("Telegram · используется Telegram API")));
        form.Children.Add(Text(TL("Получите api_id и api_hash на my.telegram.org → API development tools → Desktop. Номер, код и пароль вводятся в панели Telegram. Данные входа защищены Windows и не переносятся на другой компьютер."),true));
        var id=new TextBox{Margin=new Thickness(3)};var hash=new PasswordBox{Margin=new Thickness(3),Padding=new Thickness(5),Background=surface,Foreground=fg,BorderBrush=muted};
        try{var saved=new TelegramSecrets(TelegramDirectory).Load();if(saved!=null){id.Text=saved.ApiId.ToString();hash.ToolTip=TL("Ключ уже сохранён. Оставьте поле пустым, чтобы сохранить его.");}}catch(Exception ex){form.Children.Add(Text(TL("Не удалось прочитать подключение: ")+ex.Message,true));}
        form.Children.Add(Text("api_id"));form.Children.Add(id);form.Children.Add(Text(TL("api_hash (оставьте пустым, если уже сохранён)")));form.Children.Add(hash);
        var auto=new CheckBox{Content=TL("Подключать Telegram при запуске"),IsChecked=state.TelegramAutoConnect,Margin=new Thickness(3)};var notifications=new CheckBox{Content=TL("Уведомления на экране оператора"),IsChecked=state.TelegramNotifications,Margin=new Thickness(3)};form.Children.Add(auto);form.Children.Add(notifications);
        form.Children.Add(Button(TL("Сохранить подключение"),()=>{try{if(!int.TryParse(id.Text,out int number))throw new ArgumentException(TL("api_id должен быть числом."));var secrets=new TelegramSecrets(TelegramDirectory);string value=hash.Password.Trim();if(value=="")value=secrets.Load()?.ApiHash??"";secrets.Save(number,value);hash.Clear();state.TelegramAutoConnect=auto.IsChecked==true;state.TelegramNotifications=notifications.IsChecked==true;Persist();status.Text=TL("Подключение сохранено. Нажмите «Подключить» в панели Telegram.");}catch(Exception ex){status.Text=ex.Message;}}));
        form.Children.Add(Button(TL("Подключить / переподключить"),async()=>{try{var old=telegram;telegram=null;telegramLifetime.Cancel();telegramChatWork.Cancel();telegramSongWork?.Cancel();if(old!=null)await old.DisposeAsync();telegramChat=0;telegramHistory.Clear();telegramChats.ItemsSource=null;telegramMessages.ItemsSource=null;telegramSponsor.Content=null;await TelegramConnect();}catch(Exception ex){TelegramError(ex);}}));
        form.Children.Add(Button(TL("Выйти из аккаунта"),async()=>{if(telegram?.Ready!=true)return;try{await telegram.Request("logOut",telegramLifetime.Token);state.TelegramSongChats.Clear();Persist();}catch(Exception ex){TelegramError(ex);}}));
        form.Children.Add(Button(TL("Группы и каналы для поиска песен…"),TelegramScopes));
        form.Children.Add(Button(TL("Установить компонент просмотра фото и видео…"),()=>TelegramOpenLink("https://developer.microsoft.com/microsoft-edge/webview2/")));
    }
    async void TelegramScopes()
    {
        if(telegram?.Ready!=true){telegramStatus.Text=TL("Сначала войдите в Telegram.");return;}
        if(unigramWire!=null){try{telegramStatus.Text=T("Обновляю список групп…","Оновлюю список груп…");await unigramWire.RefreshGroups(telegramLifetime.Token);telegramStatus.Text="";}catch(Exception error){TelegramError(error);return;}}
        var dock=new DockPanel{Margin=new Thickness(12)};var title=Text(TL("Поиск песен выполняется только в отмеченных группах и каналах. Личные чаты не включаются."));DockPanel.SetDock(title,Dock.Top);dock.Children.Add(title);
        var list=new StackPanel();var checks=new List<(long,CheckBox)>();foreach(var chat in telegram.Chats.Values.Where(c=>c.SongScope).OrderBy(c=>c.Title)){var check=new CheckBox{Content=chat.Title,IsChecked=state.TelegramSongChats.Contains(chat.Id),Margin=new Thickness(5)};checks.Add((chat.Id,check));list.Children.Add(check);}
        Window? dialog=null;var save=Button(TL("Сохранить выбор"),()=>{state.TelegramSongChats=checks.Where(c=>c.Item2.IsChecked==true).Select(c=>c.Item1).ToList();Persist();dialog?.Close();});DockPanel.SetDock(save,Dock.Bottom);dock.Children.Add(save);dock.Children.Add(new ScrollViewer{Content=list});dialog=TelegramDialog(TL("Где искать песни"),dock);dialog.ShowDialog();
    }
    void TelegramSongList()
    {
        if(telegramMessages.SelectedItem is not TelegramMessage message||telegram?.Ready!=true){telegramStatus.Text=TL("Выберите сообщение со списком песен.");return;}
        TelegramSongList(message.Text);
    }
    void TelegramSongList(string sourceText)
    {
        if(telegram?.Ready!=true){telegramStatus.Text=TL("Сначала войдите в Telegram.");return;}
        var dock=new DockPanel{Margin=new Thickness(12)};var heading=Stack(Text(TL("Проверьте названия — одна песня на строку")));var titles=new TextBox{Text=string.Join(Environment.NewLine,TelegramSongs.Extract(sourceText)),AcceptsReturn=true,TextWrapping=TextWrapping.Wrap,Height=125,VerticalScrollBarVisibility=ScrollBarVisibility.Auto};heading.Children.Add(titles);
        var progress=Text(TL("Telegram ищется первым. Затем проверяются папки презентаций."),true);heading.Children.Add(progress);var scopes=Button(TL("Выбрать группы и каналы…"),TelegramScopes);heading.Children.Add(scopes);DockPanel.SetDock(heading,Dock.Top);dock.Children.Add(heading);
        var footer=new WrapPanel();DockPanel.SetDock(footer,Dock.Bottom);dock.Children.Add(footer);var results=new StackPanel();dock.Children.Add(new ScrollViewer{Content=results});
        var selected=new List<SongMatchSelection>();var work=CancellationTokenSource.CreateLinkedTokenSource(telegramLifetime.Token);telegramSongWork?.Cancel();telegramSongWork=work;Window? dialog=null;
        Button search=null!;search=Button(TL("Найти песни"),async()=>
        {
            try
            {
                if(work.IsCancellationRequested)return;search.IsEnabled=false;scopes.IsEnabled=false;selected.Clear();results.Children.Clear();
                var names=TelegramSongs.Extract(titles.Text);if(names.Count==0)throw new InvalidOperationException(TL("Введите названия песен."));
                var ids=state.TelegramSongChats.ToArray();if(ids.Length==0)throw new InvalidOperationException(TL("Выберите хотя бы одну группу или канал для поиска."));
                progress.Text=TL("Поиск в Telegram, затем в папках…");var session=telegram!;
                var token=work.Token;if(unigramWire!=null)await unigramWire.EnsureGroups(token);var found=await Task.Run(()=>TelegramSongs.Find(session,names,ids,q=>library.Search(q,token),token,message=>Dispatcher.BeginInvoke(()=>progress.Text=message)),token);
                selected=SongMatchCards(names,found,results);
                progress.Text=(found.Limited?TL("Проверены первые 20 000 документов каждого выбранного чата. В больших каналах список может быть неполным. "):"")+TL("Отметьте песни. При необходимости раскройте варианты и выберите одну версию.")+(found.Errors.Count>0?TL("\nЧасть Telegram недоступна: ")+string.Join("; ",found.Errors):"");
            }catch(Exception ex){if(ex is not OperationCanceledException)progress.Text=ex.Message;}finally{search.IsEnabled=true;scopes.IsEnabled=true;}
        });footer.Children.Add(search);
        footer.Children.Add(Button(TL("Отметить все"),()=>{foreach(var row in selected.Where(row=>row.Candidate!=null))row.Check.IsChecked=true;}));footer.Children.Add(Button(TL("Снять все"),()=>{foreach(var row in selected)row.Check.IsChecked=false;}));
        var add=Button(TL("Добавить отмеченные в очередь"),async()=>
        {
            try
            {
                footer.IsEnabled=false;var chosen=selected.Where(c=>c.Check.IsChecked==true&&c.Candidate!=null).Select(c=>c.Candidate!).ToArray();int added=0;
                var seen=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                foreach(var candidate in chosen)
                {
                    work.Token.ThrowIfCancellationRequested();string key=candidate.Path??$"tg:{candidate.Message!.ChatId}:{candidate.Message.Id}";if(!seen.Add(key))continue;
                    progress.Text=TL("Подготовка: ")+candidate.Name;string path=candidate.Path??await telegram!.ImportPresentation(candidate.Message!,work.Token);
                    work.Token.ThrowIfCancellationRequested();if(!File.Exists(path))throw new FileNotFoundException(TL("Файл больше недоступен: ")+candidate.Name);
                    if(candidate.Path==null){if(await QueueTelegramFile(path,false,work.Token))added++;}
                    else if(!state.SongQueue.Contains(path,StringComparer.OrdinalIgnoreCase)){state.SongQueue.Add(path);RefreshQueue();SchedulePreparation(path);Persist();added++;}
                }
                progress.Text=TL($"Добавлено в очередь: {added}");if(added>0)dialog?.Close();
            }catch(Exception ex){if(ex is not OperationCanceledException)progress.Text=ex.Message;}finally{footer.IsEnabled=true;}
        });footer.Children.Add(add);footer.Children.Add(Button(TL("Отмена"),()=>dialog?.Close()));
        dialog=TelegramDialog(TL("Песни из выбранного сообщения"),dock,850,750);dialog.Closed+=(s,e)=>work.Cancel();dialog.ShowDialog();work.Cancel();work.Dispose();if(telegramSongWork==work)telegramSongWork=null;
    }
    sealed class TelegramMessageConverter(TelegramSession? session,bool ukrainian):System.Windows.Data.IValueConverter
    {
        string TL(string text)=>ukrainian?TelegramLanguage.Get(text):text;
        public object Convert(object value,Type targetType,object parameter,System.Globalization.CultureInfo culture)
        {
            if(value is not TelegramMessage message)return "";string sender=message.Outgoing?TL("Вы"):session?.Users.GetValueOrDefault(message.SenderId)??session?.Chats.GetValueOrDefault(message.SenderId)?.Title??"";
            string state=message.State switch{"messageSendingStatePending"=>TL(" · отправляется…"),"messageSendingStateFailed"=>TL(" · ошибка отправки"),_=>message.Outgoing?(session?.ReadOutbox.GetValueOrDefault(message.ChatId)>=message.Id?TL(" · прочитано"):TL(" · отправлено")):""};
            return sender+" · "+message.Date.ToString("dd.MM HH:mm")+state+"\n"+message.Summary+(message.FileId!=0&&message.Text.Length>0?"\n"+message.Name:"");
        }
        public object ConvertBack(object value,Type targetType,object parameter,System.Globalization.CultureInfo culture)=>throw new NotSupportedException();
    }
}
