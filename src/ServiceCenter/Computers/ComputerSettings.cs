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
        foreach(var key in new[]{"comparison","speech","assistant"})settingsForms.Remove(key);
        if(connection){settingsForms.Remove("computers");refreshComputers=null;refreshComparisonSettings=null;}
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
                Note(T("Выберите адрес этого ПК. Передайте код только второму оператору. Срок действия — 10 минут.",
                       "Оберіть адресу цього ПК. Передайте код лише другому оператору. Термін дії — 10 хвилин."));
                var addresses=ComparisonAddresses();
                var address=new ComboBox{ItemsSource=addresses,SelectedIndex=0,Margin=new Thickness(3),Tag="ComputerAddress"};
                form.Children.Add(address);
                Note(T("127.0.0.1 подходит только для проверки на одном ПК.","127.0.0.1 підходить лише для перевірки на одному ПК."));
                Command("InviteComputer",T("Создать код","Створити код"),async()=>await Change(async()=>{
                    var ip=IPAddress.Parse((string)address.SelectedItem);
                    return await Task.Run(()=>ComputerPair.Invite(ip,47634));
                }),true);
            }
            else
            {
                Heading(T("Код с основного компьютера","Код з основного комп’ютера"));
                var code=new TextBox{MaxLength=2048,Margin=new Thickness(3),Tag="ComputerCode"};
                form.Children.Add(code);
                Command("JoinComputer",T("Подключиться","Підключитися"),async()=>await Change(()=>Task.FromResult<ComputerPair?>(ComputerPair.Join(code.Text))),true);
            }
        }
        else if(pair is {Saved:false})
        {
            if(primary)
            {
                Note(T("На втором ПК откройте «Настройки → Компьютеры» и вставьте этот одноразовый код.",
                       "На другому ПК відкрийте «Налаштування → Комп’ютери» й вставте цей одноразовий код."));
                form.Children.Add(new TextBox{Text=pair.Invitation,IsReadOnly=true,Margin=new Thickness(3),Tag="Invitation"});
                Command("CopyComputer",T("Копировать код","Копіювати код"),()=>{
                    try{Clipboard.SetText(pair.Invitation);}catch{error.Text=T("Выделите код и нажмите Ctrl+C.","Виділіть код і натисніть Ctrl+C.");}
                },true);
            }
            Note(primary?T("Ожидание второго компьютера…","Очікування другого комп’ютера…"):T("Подключаемся…","Підключаємося…"));
            Command("CancelComputer",T("Отменить","Скасувати"),async()=>await Change(()=>Task.FromResult<ComputerPair?>(null)));
        }
        else
        {
            if(pair!=null)
            {
                var connection=Text("");connection.Tag="ComputerStatus";form.Children.Add(connection);
                var songs=Text("",true);var ai=Text("",true);var captions=Text("",true);
                form.Children.Add(songs);form.Children.Add(ai);form.Children.Add(captions);
                refreshComputers=()=>{
                    connection.Text=pair.Peer+"   ·   "+(computerOnline?T("На связи","На зв’язку"):T("Нет связи","Немає зв’язку"));
                    string waiting=T("ожидание","очікування");
                    songs.Text=T("Песни и материалы   ·   ","Пісні й матеріали   ·   ")+(TransferReady?T("готово","готово"):waiting);
                    ai.Text=T("Джарвис   ·   ","Джарвіс   ·   ")+(!pair.Model?T("локально","локально"):computerModelStatus!=""?computerModelStatus:
                        assistantRelay!=null?T("доступ открыт","доступ відкрито"):waiting);
                    captions.Text=T("Субтитры   ·   ","Субтитри   ·   ")+((computerCaption??speechReceiver?.Buffer.Snapshot())?.State switch{
                        "connected"=>T("идёт распознавание","триває розпізнавання"),"paused"=>T("пауза","пауза"),"waiting"=>T("запустите распознавание","запустіть розпізнавання"),
                        _=>T("выключены","вимкнено")});
                };
                refreshComputers();
                var compare=Command("CompareLinked",T("Сравнить песни","Порівняти пісні"),OpenComparison);
                compare.IsEnabled=ComparisonConnected;
                refreshComputers+=()=>compare.IsEnabled=ComparisonConnected;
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
                if(!primary)Note(T("Откройте распознавание в разделе «Компоненты». Поле кода оставьте пустым и нажмите «Начать».",
                    "Відкрийте розпізнавання в розділі «Компоненти». Поле коду залиште порожнім і натисніть «Почати»."));
                Note(T("Адрес основного ПК. Если он изменился, исправьте его на обоих компьютерах.","Адреса основного ПК. Якщо вона змінилася, виправте її на обох комп’ютерах."));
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
                    await Change(()=>Task.FromResult<ComputerPair?>(pair with{Address=pair.Address with{Host=value},Model=model.IsChecked==true,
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
        form.Children.Add(error);
    }
}
