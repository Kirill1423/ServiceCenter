// SPDX-License-Identifier: GPL-3.0-only
using System.IO;
using System.Net;
using System.Windows;
using System.Windows.Controls;
using ServiceCenter.Computers;
using ServiceCenter.Speech;

namespace ServiceCenter;

public sealed partial class MainWindow
{
    void RefreshComputerPages(bool connection=true)
    {
        if(closingWindow)return;
        UpdateLinkBadge();foreach(var key in new[]{"comparison","speech","assistant"})settingsForms.Remove(key);
        if(connection){settingsForms.Remove("components");renderPeerCatalog=null;settingsForms.Remove("computers");refreshComputers=null;refreshComparisonSettings=null;}
        if(settingsRoot!=null&&center.Content==settingsRoot&&!settingsForms.ContainsKey(settingsCategory))
            SelectSettingsCategory(settingsCategory);
        refreshComputers?.Invoke();
    }
    void LinkShortcut(StackPanel form)
    {
        form.Children.Add(Text(T("Подключение настраивается для всех служб сразу.","Підключення налаштовується для всіх служб одразу."),true));
        form.Children.Add(Button(T("Компьютеры","Комп’ютери"),()=>SelectSettingsCategory("computers")));
    }
    void ComputerSettings(StackPanel form)
    {
        void Heading(string value)=>form.Children.Add(new TextBlock{Text=value,Style=(Style)FindResource("SectionHeading"),Margin=new Thickness(3,12,3,5)});
        void Note(string value)=>form.Children.Add(Text(value,true));
        void Manual(params FrameworkElement[] items)
        {
            var toggle=Button(T("Ручное подключение","Ручне підключення"),()=>{
                var visible=items[0].Visibility!=Visibility.Visible;
                foreach(var item in items)item.Visibility=visible?Visibility.Visible:Visibility.Collapsed;
            });
            toggle.Tag="ManualComputer";
            form.Children.Insert(form.Children.IndexOf(items[0]),toggle);
            foreach(var item in items)item.Visibility=Visibility.Collapsed;
        }
        Button Command(string tag,string title,Action click,bool accent=false)
        {
            var button=Button(title,click);button.Tag=tag;
            if(accent)button.Style=(Style)FindResource("AccentButton");
            form.Children.Add(button);return button;
        }
        bool primary=state.ComparisonPrimary;
        var pair=computerPair;
        Heading(state.ComputerName+"   ·   "+ComputerSetup.From(state).RoleTitle);
        var error=Text(computerError,true);
        async Task Change(Func<Task<ComputerPair?>> next)
        {
            if(computerBusy||closingWindow)return;
            if(ServiceRunning||!AssistantIdle||modelJob!=null)
            {error.Text=T("Сначала завершите служение и запросы Джарвиса.","Спершу завершіть служіння й запити Джарвіса.");return;}
            if(pair==null&&(ComparisonConnected||comparisonConnecting!=null||assistantPair!=null||assistantRelay!=null||speechReceiver!=null||speechStarting))
            {error.Text=T("Остановите отдельные подключения песен, субтитров и Джарвиса в их разделах.","Зупиніть окремі підключення пісень, субтитрів і Джарвіса в їхніх розділах.");return;}
            computerBusy=true;form.IsEnabled=false;
            try
            {
                var replacement=await next();
                if(closingWindow)return;
                await StopComputer();
                if(closingWindow)return;
                if(replacement==null)File.Delete(PairFile);
                else if(replacement.Saved)replacement.Save(PairFile);
                computerError="";computerPair=null;computerDamaged=false;
                if(replacement!=null)StartComputer(replacement);
            }
            catch(TimeoutException){computerError=T("Не найден единственный основной ПК. Проверьте сеть или выберите ручное подключение.","Не знайдено єдиний основний ПК. Перевірте мережу або виберіть ручне підключення.");}
            catch(Exception){computerError=T("Проверьте код, локальный адрес и доступ к папке настроек.","Перевірте код, локальну адресу й доступ до папки налаштувань.");}
            finally{computerBusy=false;form.IsEnabled=true;RefreshComputerPages();}
        }
        if(pair==null&&!computerDamaged)
        {
            Note(T("Один код связывает песни, субтитры и Джарвиса. Оба компьютера должны быть в одной локальной сети.",
                   "Один код поєднує пісні, субтитри й Джарвіса. Обидва комп’ютери мають бути в одній локальній мережі."));
            Command("ComputerSetup",T("Выбрать роль в мастере","Вибрати роль у майстрі"),OpenComputerSetup);
            if(state.Standalone)
                Note(T("Выберите роль «Основной компьютер» или «Второй компьютер».","Виберіть роль «Основний комп’ютер» або «Другий комп’ютер»."));
            else if(primary)
            {
                Heading(T("Подключить второй компьютер","Підключити другий комп’ютер"));
                Note(T("Выберите адрес этого ПК. Разрешите поиск на 10 минут.",
                       "Оберіть адресу цього ПК. Дозвольте пошук на 10 хвилин."));
                var addresses=ComparisonAddresses();
                var address=new ComboBox{ItemsSource=addresses,SelectedIndex=0,Margin=new Thickness(3),Tag="ComputerAddress"};
                form.Children.Add(address);
                Note(T("127.0.0.1 подходит только для проверки на одном ПК.","127.0.0.1 підходить лише для перевірки на одному ПК."));
                Command("InviteComputer",T("Разрешить подключение","Дозволити підключення"),async()=>await Change(async()=>{
                    var ip=IPAddress.Parse((string)address.SelectedItem);
                    return await Task.Run(()=>ComputerPair.Invite(ip,ComputerDiscovery.Port));
                }),true);
            }
            else
            {
                Note(T("На основном ПК нажмите «Разрешить подключение». Здесь появятся шесть цифр.",
                       "На основному ПК натисніть «Дозволити підключення». Тут з’являться шість цифр."));
                Command("DiscoverComputer",T("Найти основной ПК","Знайти основний ПК"),async()=>await Change(async()=>{
                    error.Text=T("Ищем основной ПК…","Шукаємо основний ПК…");
                    var found=await ComputerDiscovery.Find(null,CancellationToken.None,ComputerLoopbackOnly);
                    return found==null?throw new TimeoutException():new ComputerPair(found,null);
                }),true);
                var label=Text(T("Длинный код с основного ПК","Довгий код з основного ПК"),true);
                form.Children.Add(label);
                var code=new TextBox{MaxLength=2048,Margin=new Thickness(3),Tag="ComputerCode"};
                form.Children.Add(code);
                var join=Command("JoinComputer",T("Подключиться","Підключитися"),async()=>await Change(()=>Task.FromResult<ComputerPair?>(ComputerPair.Join(code.Text))),true);
                Manual(label,code,join);
            }
        }
        else if(pair is {Saved:false})
        {
            if(computerPrompt is {} request)
            {
                Heading(request.Peer);
                if(primary)
                {
                    Note(T("Введите шесть цифр со второго ПК в течение двух минут.","Введіть шість цифр з другого ПК протягом двох хвилин."));
                    var pin=new TextBox{Tag="EnterComputerPin",MaxLength=6,FontSize=26,Margin=new Thickness(3),
                        Width=204,HorizontalAlignment=HorizontalAlignment.Left,HorizontalContentAlignment=HorizontalAlignment.Center};
                    form.Children.Add(pin);
                    void Submit()
                    {
                        if(request.Submit(pin.Text)){pin.IsEnabled=false;return;}
                        error.Text=pin.Text.Length==6&&pin.Text.All(char.IsAsciiDigit)
                            ?T($"Код не совпал. Осталось попыток — {request.Attempts}",$"Код не збігається. Залишилося спроб — {request.Attempts}")
                            :T("Введите ровно шесть цифр.","Введіть рівно шість цифр.");
                        pin.Focus();pin.SelectAll();
                    }
                    pin.KeyDown+=(_,e)=>{if(e.Key==System.Windows.Input.Key.Enter){e.Handled=true;Submit();}};
                    Command("VerifyComputerPin",T("Проверить код","Перевірити код"),Submit,true);
                }
                else
                {
                    Note(T("Подтвердите, только если вы только что ввели код на основном ПК и видите там имя этого компьютера.",
                           "Підтвердьте, лише якщо ви щойно ввели код на основному ПК й бачите там ім’я цього комп’ютера."));
                    Command("ConfirmComputer",T("Завершить подключение","Завершити підключення"),request.Confirm,true);
                }
            }
            else if(awaitingConfirmation)Note(T("Код принят. Завершите подключение на втором ПК.","Код прийнято. Завершіть підключення на другому ПК."));
            else if(primary)
            {
                Note(T("На втором ПК нажмите «Найти основной ПК». Здесь появится поле для кода.",
                       "На другому ПК натисніть «Знайти основний ПК». Тут з’явиться поле для коду."));
                var invite=new TextBox{Text=pair.Invitation,IsReadOnly=true,Margin=new Thickness(3),Tag="Invitation"};
                form.Children.Add(invite);
                var copy=Command("CopyComputer",T("Копировать длинный код","Копіювати довгий код"),()=>{
                    try{Clipboard.SetText(pair.Invitation);}catch{error.Text=T("Выделите код и нажмите Ctrl+C.","Виділіть код і натисніть Ctrl+C.");}
                });
                Manual(invite,copy);
            }
            else if(shortCode!="")
            {
                Note(T("Введите этот код на основном ПК в течение двух минут.","Введіть цей код на основному ПК протягом двох хвилин."));
                form.Children.Add(new TextBlock{Tag="ShowComputerPin",Text=shortCode,Foreground=accent,
                    FontSize=36,FontWeight=FontWeights.SemiBold,Margin=new Thickness(4,6,4,10)});
            }
            else Note(T("Подключаемся…","Підключаємося…"));
            Command("CancelComputer",T("Отменить","Скасувати"),async()=>await Change(()=>Task.FromResult<ComputerPair?>(null)));
        }
        else
        {
            if(pair!=null)
            {
                var title=new DockPanel{Margin=new Thickness(0,5,0,3)};
                var check=Button(T("Проверить связь","Перевірити зв’язок"),async()=>await CheckComputer());
                check.Tag="CheckComputer";DockPanel.SetDock(check,Dock.Right);title.Children.Add(check);
                var connection=Text("");connection.Tag="ComputerStatus";connection.FontWeight=FontWeights.SemiBold;
                connection.VerticalAlignment=VerticalAlignment.Center;title.Children.Add(connection);form.Children.Add(title);
                var result=Text("",true);result.Tag="CheckResult";form.Children.Add(result);
                TextBlock Row(string title,string tag)
                {
                    var grid=new Grid{Margin=new Thickness(4,7,4,7)};
                    grid.ColumnDefinitions.Add(new(){Width=new GridLength(2,GridUnitType.Star)});
                    grid.ColumnDefinitions.Add(new(){Width=new GridLength(3,GridUnitType.Star)});
                    var label=Text(title);var value=Text("",true);value.Tag=tag;
                    label.VerticalAlignment=value.VerticalAlignment=VerticalAlignment.Center;
                    Grid.SetColumn(value,1);grid.Children.Add(label);grid.Children.Add(value);
                    form.Children.Add(new Border{BorderBrush=new System.Windows.Media.SolidColorBrush(System.Windows.Media.Color.FromRgb(48,65,83)),
                        BorderThickness=new Thickness(0,1,0,0),Child=grid});
                    return value;
                }
                var songs=Row(T("Песни и материалы","Пісні й матеріали"),"SongLink");
                var ai=Row(T("Джарвис","Джарвіс"),"ModelLink");
                var memory=Row(T("Чат и память","Чат і пам’ять"),"JournalLink");
                var captions=Row(T("Субтитры","Субтитри"),"CaptionLink");
                var actions=new WrapPanel();
                var compare=Button(T("Сравнить песни","Порівняти пісні"),OpenComparison);compare.Tag="CompareLinked";
                actions.Children.Add(compare);
                actions.Children.Add(Button(T("Компоненты","Компоненти"),()=>SelectSettingsCategory("components")));
                form.Children.Add(actions);
                var muted=songs.Foreground;
                void Status(TextBlock item,bool ready,string value)
                {
                    if(item.Text!=value)item.Text=value;
                    item.Foreground=ready?accent:muted;
                }
                refreshComputers=()=>{
                    bool online=computerOnline;
                    Status(connection,online,pair.Peer+"   ·   "+(online?T("На связи","На зв’язку"):T("Нет связи","Немає зв’язку")));
                    check.IsEnabled=!checkingComputer;
                    result.Text=checkResult;result.Visibility=checkResult==""?Visibility.Collapsed:Visibility.Visible;
                    string offline=T("Нет связи с другим ПК","Немає зв’язку з іншим ПК");
                    string waiting=T("Подключаемся…","Підключаємося…");
                    bool transfer=online&&TransferReady&&peerReport?.Materials!=false;
                    Status(songs,transfer,!online?offline:transfer?T("Готовы к обмену","Готові до обміну"):waiting);
                    compare.IsEnabled=online&&ComparisonConnected;
                    bool peerAllows=peerReport?.Model??(!primary||computerModelStatus!="");
                    bool failed=computerModelFailed||peerReport?.ModelFailed==true;
                    bool modelReady=online&&pair.Model&&!failed&&(primary?assistantPair!=null:peerReport?.UsingModel==true);
                    Status(ai,modelReady,!pair.Model?T("Локальный режим","Локальний режим"):!online?offline:
                        !peerAllows?T("Включите на другом ПК","Увімкніть на іншому ПК"):
                        failed?T("Проверьте Ollama на втором ПК","Перевірте Ollama на другому ПК"):
                        primary?computerModelStatus!=""?computerModelStatus:waiting:
                        modelReady?state.AssistantModel:assistantRelay!=null?T("Доступ открыт","Доступ відкрито"):computerModelStatus);
                    bool shared=online&&(primary?sharedPair!=null:peerReport?.Shared==true);
                    Status(memory,shared,!pair.Journal?T("Отдельно на каждом ПК","Окремо на кожному ПК"):
                        !online?offline:shared?T("Общие на втором ПК","Спільні на другому ПК"):
                        peerReport?.Journal==false?T("Включите на другом ПК","Увімкніть на іншому ПК"):T("Ожидаем Джарвиса","Очікуємо Джарвіса"));
                    var caption=(computerCaption??speechReceiver?.Buffer.Snapshot())?.State;
                    Status(captions,online&&caption=="connected",!online?offline:caption switch{
                        "connected"=>T("Идёт распознавание","Триває розпізнавання"),"paused"=>T("Пауза","Пауза"),
                        "waiting"=>T("Запустите распознавание на втором ПК","Запустіть розпізнавання на другому ПК"),
                        _=>T("Выключены на втором ПК","Вимкнено на другому ПК")});
                };
                refreshComputers+=AddServiceControls(form,pair);AddLoadPanel(form,pair);
                refreshComputers();
                Heading(T("Службы и адрес","Служби й адреса"));
                Note(T("Песни доступны сразу. Передача материалов и сравнение запускаются вручную. Для Джарвиса включите доступ на обоих ПК.",
                    "Пісні доступні відразу. Передавання матеріалів і порівняння запускаються вручну. Для Джарвіса ввімкніть доступ на обох ПК."));
                CheckBox Option(string label,bool value)
                {
                    var box=new CheckBox{Content=new TextBlock{Text=label,TextWrapping=TextWrapping.Wrap},IsChecked=value,Margin=new Thickness(4,6,4,6)};
                    form.Children.Add(box);return box;
                }
                var model=Option(primary?T("Использовать Джарвиса второго ПК","Використовувати Джарвіса другого ПК"):
                    T("Предоставить основному ПК доступ к местной модели","Надати основному ПК доступ до місцевої моделі"),pair.Model);
                var journal=Option(T("Общий чат и память Джарвиса на втором ПК","Спільний чат і пам’ять Джарвіса на другому ПК"),pair.Journal);
                journal.IsEnabled=pair.Model;model.Click+=(_,_)=>journal.IsEnabled=model.IsChecked==true;
                var speech=primary?null:Option(T("Передавать текст субтитров на основной ПК","Передавати текст субтитрів на основний ПК"),pair.Captions);
                var captionOptions=speech==null?null:CaptionSettings(form,pair,speech);
                Note(T("Адрес основного ПК определяется автоматически. Если поиск недоступен, укажите его на обоих ПК.","Адреса основного ПК визначається автоматично. Якщо пошук недоступний, укажіть її на обох ПК."));
                var address=new TextBox{Tag="LinkedComputerAddress",Text=pair.Address.Host,MaxLength=15,Margin=new Thickness(3)};
                form.Children.Add(address);
                if(primary)Note(T("Адреса этого ПК   ·   ","Адреси цього ПК   ·   ")+string.Join(", ",ComparisonAddresses()));
                Command("ReconnectComputer",T("Применить и переподключить","Застосувати й перепідключити"),async()=>{
                    var value=address.Text.Trim();
                    if(!IPAddress.TryParse(value,out var ip)||ip.GetAddressBytes().Length!=4||!SpeechPairing.LocalAddress(ip)||ip.ToString()!=value)
                    {
                        error.Text=T("Введите локальный IPv4-адрес основного ПК.","Введіть локальну IPv4-адресу основного ПК.");
                        address.Focus();address.SelectAll();return;
                    }
                    if(computerBusy||ServiceRunning||!AssistantIdle||modelJob!=null){error.Text=T("Завершите служение и текущие операции.","Завершіть служіння й поточні операції.");return;}
                    bool allowMic=captionOptions?.Invoke()==true;
                    if(!TryPersist())return;
                    await Change(()=>Task.FromResult<ComputerPair?>(pair with{RemoteMic=allowMic,Address=pair.Address with{Host=value},Model=model.IsChecked==true,
                        Journal=model.IsChecked==true&&journal.IsChecked==true,Captions=speech?.IsChecked==true}));
                },true);
            }
            else Note(T("Не удалось прочитать привязку Windows. Удалите её и создайте новую на обоих ПК.",
                        "Не вдалося прочитати прив’язку Windows. Видаліть її та створіть нову на обох ПК."));
            Command("ForgetComputer",T("Удалить привязку","Видалити прив’язку"),async()=>{
                if(AppDialogs.Confirm(this,T("Удалить привязку?","Видалити прив’язку?"),
                    T("Обмен остановится. Для повторного подключения удалите привязку и на другом ПК и создайте новый код.",
                      "Обмін зупиниться. Для повторного підключення видаліть прив’язку й на іншому ПК та створіть новий код."),()=>{},state.Language=="uk"))
                    await Change(()=>Task.FromResult<ComputerPair?>(null));
            });
        }
        if(pair?.Saved!=true)AddLoadPanel(form,null);form.Children.Add(error);
    }
}
