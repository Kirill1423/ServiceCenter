// SPDX-License-Identifier: GPL-3.0-only
using System.IO;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Windows;
using System.Windows.Controls;
using ServiceCenter.Comparison;
using ServiceCenter.Speech;

namespace ServiceCenter;

public sealed partial class MainWindow
{
    ComparisonHost? comparisonHost;
    string comparisonRemoteCode="";
    bool ComparisonConnected=>comparisonHost!=null||comparisonRemoteCode.Length>0;
    CancellationTokenSource? comparisonConnecting;
    Task? comparisonConnectTask;
    Action? refreshComparisonSettings;

    async Task DisconnectComparison()
    {
        comparisonConnecting?.Cancel();
        if(comparisonConnectTask!=null)await comparisonConnectTask;
        comparisonRemoteCode="";
        comparisonChecks.Clear();transferLifetime?.Cancel();
        if(remoteTransfers!=null)await remoteTransfers;
        remoteTransfers=null;transferLifetime?.Dispose();transferLifetime=null;
        var session=comparisonHost;comparisonHost=null;
        if(session!=null)await session.DisposeAsync();
    }
    static List<string> ComparisonAddresses()
    {
        var addresses=NetworkInterface.GetAllNetworkInterfaces().Where(a=>a.OperationalStatus==OperationalStatus.Up)
            .SelectMany(a=>a.GetIPProperties().UnicastAddresses).Select(a=>a.Address)
            .Where(ip=>ip.AddressFamily==AddressFamily.InterNetwork&&!IPAddress.IsLoopback(ip)&&SpeechPairing.LocalAddress(ip))
            .Select(ip=>ip.ToString()).Distinct().ToList();
        addresses.Add("127.0.0.1");return addresses;
    }
    void ComparisonSettings(StackPanel form)
    {
        if(ComputerMode)
        {
            LinkShortcut(form);
            form.Children.Add(Button(T("К сравнению песен","До порівняння пісень"),OpenComparison));
            form.Children.Add(PairedSongsOption());
            return;
        }
        var role=Options([T("Основной компьютер","Основний комп’ютер"),T("Второй компьютер","Другий комп’ютер"),T("Автономно","Автономно")],state.Standalone?2:state.ComparisonPrimary?0:1);
        role.Tag="ComparisonRole";
        var hint=Text("",true);
        form.Children.Add(Text(T("Роль этого компьютера","Роль цього комп’ютера")));form.Children.Add(role);form.Children.Add(hint);
        var primary=new StackPanel();
        var addresses=ComparisonAddresses();
        int index=addresses.IndexOf(state.ComparisonAddress);
        if(index<0&&state.SpeechAddress!="127.0.0.1")index=addresses.IndexOf(state.SpeechAddress);
        var ip=Options(addresses.ToArray(),Math.Max(0,index));ip.Tag="ComparisonIP";
        var port=new TextBox{Text=state.ComparisonPort.ToString(),Tag="ComparisonPort",Margin=new Thickness(3)};
        var network=new Grid();
        network.ColumnDefinitions.Add(new(){Width=new GridLength(3,GridUnitType.Star)});
        network.ColumnDefinitions.Add(new(){Width=new GridLength(1,GridUnitType.Star),MinWidth=90});
        var ipGroup=new StackPanel{Children={Text(T("Адрес в локальной сети","Адреса в локальній мережі")),ip}};
        var portGroup=new StackPanel{Children={Text("Порт"),port}};Grid.SetColumn(portGroup,1);
        network.Children.Add(ipGroup);network.Children.Add(portGroup);primary.Children.Add(network);
        var addressHint=Text(T("127.0.0.1 работает только на этом компьютере. Для второго ПК выберите адрес локальной сети.",
            "127.0.0.1 працює лише на цьому комп’ютері. Для другого ПК виберіть адресу локальної мережі."),true);
        primary.Children.Add(addressHint);
        void RefreshAddress()=>addressHint.Visibility=(string?)ip.SelectedItem=="127.0.0.1"?Visibility.Visible:Visibility.Collapsed;
        ip.SelectionChanged+=(_,_)=>RefreshAddress();RefreshAddress();
        var ownCode=new TextBox{Tag="ComparisonCode",IsReadOnly=true,Margin=new Thickness(3),VerticalContentAlignment=VerticalAlignment.Center};
        var note=Text("",true);note.Tag="ComparisonConnectionStatus";
        var copy=Button(T("Копировать код","Копіювати код"),()=>
        {
            try{Clipboard.SetText(ownCode.Text);note.Text=T("Код скопирован. Передайте его только второму оператору.","Код скопійовано. Передайте його лише другому оператору.");}
            catch{ownCode.SelectAll();ownCode.Focus();note.Text=T("Нажмите Ctrl+C","Натисніть Ctrl+C");}
        });
        copy.Tag="CopyComparisonCode";
        var sharing=new DockPanel();DockPanel.SetDock(copy,Dock.Right);sharing.Children.Add(copy);sharing.Children.Add(ownCode);
        var codePanel=new StackPanel{Children={Text(T("Код для второго компьютера","Код для другого комп’ютера")),sharing}};
        primary.Children.Add(codePanel);form.Children.Add(primary);
        var remote=new TextBox{Tag="RemoteComparisonCode",Margin=new Thickness(3),MaxLength=2048,Text=comparisonRemoteCode};
        var secondary=new StackPanel{Children={Text(T("Код основного компьютера","Код основного комп’ютера")),remote}};
        form.Children.Add(secondary);
        var actions=new WrapPanel{Margin=new Thickness(0,10,0,2)};
        var save=Button(T("Сохранить","Зберегти"),()=>{});save.Tag="SaveComparisonSettings";
        var connect=Button("",()=>{});connect.Tag="StartComparison";
        var open=Button(T("К сравнению песен","До порівняння пісень"),OpenComparison);open.Tag="OpenComparison";
        var cancel=Button(T("Отменить","Скасувати"),()=>comparisonConnecting?.Cancel());
        actions.Children.Add(save);actions.Children.Add(connect);actions.Children.Add(open);actions.Children.Add(cancel);
        form.Children.Add(actions);form.Children.Add(note);
        form.Children.Add(Text(T("Обмен материалами","Обмін матеріалами")));
        var indicator=Text("",true);indicator.Tag="MaterialConnection";form.Children.Add(indicator);
        var automatic=PairedSongsOption();
        form.Children.Add(automatic);
        form.Children.Add(Text(T("Основной ПК отправляет титры, второй — версию для зала. Другие материалы отправляйте через правую кнопку мыши. Входящие сохраняются в «Материалы → Полученные» без вывода на экран.",
            "Основний ПК надсилає титри, другий — версію для зали. Інші матеріали надсилайте правою кнопкою миші. Отримане зберігається в «Матеріали → Отримані» без виведення на екран."),true));
        form.Children.Add(Text(T("Роль и параметры сети сохраняются. Код действует только в текущем сеансе. Очереди и музыка остаются на своих компьютерах.",
            "Роль і параметри мережі зберігаються. Код діє лише в поточному сеансі. Черги й музика залишаються на своїх комп’ютерах."),true));
        void Refresh()
        {
            bool main=role.SelectedIndex==0;
            bool busy=comparisonConnecting!=null;
            bool connected=ComparisonConnected;
            primary.Visibility=main?Visibility.Visible:Visibility.Collapsed;
            bool solo=role.SelectedIndex==2;
            secondary.Visibility=role.SelectedIndex==1?Visibility.Visible:Visibility.Collapsed;
            connect.Visibility=solo?Visibility.Collapsed:Visibility.Visible;
            automatic.IsEnabled=!solo;
            hint.Text=main?T("Здесь находится исходный текст. После подключения выберите песни под очередью и нажмите «Передать выбранные».",
                "Тут міститься початковий текст. Після підключення виберіть пісні під чергою та натисніть «Передати вибрані»."):
                T("Вставьте код, полученный от основного компьютера. Здесь можно проверить и исправить местные презентации.",
                "Вставте код, отриманий від основного комп’ютера. Тут можна перевірити й виправити місцеві презентації.");
            if(solo)hint.Text=T("Для обмена песнями выберите основной или второй компьютер.","Для обміну піснями виберіть основний або другий комп’ютер.");
            role.IsEnabled=network.IsEnabled=remote.IsEnabled=!connected&&!busy;
            ownCode.Text=comparisonHost?.Code??"";
            if(connected&&!main)remote.Text=comparisonRemoteCode;
            codePanel.Visibility=comparisonHost==null?Visibility.Collapsed:Visibility.Visible;
            open.Visibility=connected?Visibility.Visible:Visibility.Collapsed;
            save.Visibility=!connected&&!busy?Visibility.Visible:Visibility.Collapsed;
            cancel.Visibility=busy?Visibility.Visible:Visibility.Collapsed;
            connect.IsEnabled=!busy&&!solo;
            connect.Style=(Style)FindResource(connected?typeof(Button):"AccentButton");
            open.Style=(Style)FindResource("AccentButton");
            connect.Content=connected?(main?T("Закрыть доступ","Закрити доступ"):T("Отключиться","Від’єднатися")):
                (main?T("Открыть доступ","Відкрити доступ"):T("Подключиться","Підключитися"));
            indicator.Foreground=TransferReady?accent:muted;
            indicator.Text=TransferReady?T("Обмен доступен","Обмін доступний"):connected&&main?
                T("Ожидание второго компьютера","Очікування другого комп’ютера"):connected?
                T("Для обмена подключитесь заново. На обоих ПК нужна версия 0.25.0 или новее.",
                  "Для обміну підключіться знову. На обох ПК потрібна версія 0.25.0 або новіша."):T("Обмен отключён","Обмін вимкнено");
            note.Foreground=connected?accent:muted;
            note.Text=busy?T("Подключение…","Підключення…"):connected?
                (main?T("Доступ открыт. Для сравнения отметьте нужные песни.","Доступ відкрито. Для порівняння позначте потрібні пісні."):
                    T("Основной компьютер доступен.","Основний комп’ютер доступний.")):T("Нет подключения","Немає підключення");
        }
        refreshComparisonSettings=Refresh;
        role.SelectionChanged+=(_,_)=>Refresh();
        bool Save()
        {
            bool main=role.SelectedIndex==0;
            if(main)
            {
                if(ip.SelectedItem is not string address||!int.TryParse(port.Text,out int number)||number<1024||number>65535||number==state.SpeechPort)
                {
                    note.Text=T("Укажите свободный порт от 1024 до 65535, отличный от порта субтитров.","Вкажіть вільний порт від 1024 до 65535, відмінний від порту субтитрів.");
                    port.Focus();return false;
                }
                state.ComparisonAddress=address;state.ComparisonPort=number;
            }
            state.Standalone=role.SelectedIndex==2;
            state.ComparisonPrimary=main||state.Standalone;
            if(!state.ComparisonPrimary)StopPhoneBot();else refreshBotPanel?.Invoke();
            if(!TryPersist())return false;
            settingsForms.Remove("computers");
            RefreshComputerSummary();
            note.Text=T("Настройки сохранены.","Налаштування збережено.");return true;
        }
        save.Click+=(_,_)=>Save();
        async Task Connect(bool main,string code)
        {
            using var pending=comparisonConnecting=new CancellationTokenSource();
            refreshComparisonSettings?.Invoke();
            string? error=null;
            try
            {
                if(main)
                {
                    var address=IPAddress.Parse(state.ComparisonAddress);
                    int number=state.ComparisonPort;
                    var session=await Task.Run(()=>new ComparisonHost(address,number,[],Path.Combine(store.DirectoryPath,"comparison-cache")),pending.Token);
                    if(pending.IsCancellationRequested||closingWindow){await session.DisposeAsync();return;}
                    session.ReceiveMaterials=(stream,plans,token)=>ListenMaterials(new MaterialChannel(stream,InboxPath,ReceiveMaterial){SupportsPlans=plans},token);
                    comparisonHost=session;
                }
                else
                {
                    await ComparisonLink.Fetch(code,pending.Token,probe:true);
                    pending.Token.ThrowIfCancellationRequested();
                    MaterialChannel channel;
                    try{channel=await MaterialChannel.Connect(code,InboxPath,ReceiveMaterial,pending.Token);}
                    catch(System.Text.Json.JsonException)
                    {
                        // The older comparison-only host returns an empty probe array.
                        if(!pending.IsCancellationRequested&&!closingWindow)comparisonRemoteCode=code;
                        return;
                    }
                    if(closingWindow||pending.IsCancellationRequested){channel.Close();return;}
                    comparisonRemoteCode=code;
                    transferLifetime=new CancellationTokenSource();
                    remoteTransfers=ListenMaterials(channel,transferLifetime.Token);
                }
            }
            catch(OperationCanceledException)when(pending.IsCancellationRequested){}
            catch(Exception)
            {
                error=main?T("Не удалось открыть доступ. Проверьте адрес и порт.","Не вдалося відкрити доступ. Перевірте адресу й порт."):
                    T("Проверьте код, доступ на основном ПК и подключение к одной сети.","Перевірте код, доступ на основному ПК й підключення до однієї мережі.");
            }
            finally
            {
                comparisonConnecting=null;
                if(!closingWindow){refreshComparisonSettings?.Invoke();if(error!=null)note.Text=error;}
            }
        }
        connect.Click+=async(_,_)=>
        {
            if(comparisonConnecting!=null||closingWindow||role.SelectedIndex==2)return;
            if(ComparisonConnected)
            {
                form.IsEnabled=false;
                try{await CloseComparison();remote.Clear();refreshComparisonSettings?.Invoke();}
                finally{form.IsEnabled=true;}
                return;
            }
            if(!Save())return;
            comparisonConnectTask=Connect(state.ComparisonPrimary,remote.Text.Trim());
            await comparisonConnectTask;
            comparisonConnectTask=null;
        };
        remote.KeyDown+=(_,e)=>{if(e.Key==System.Windows.Input.Key.Enter&&connect.IsEnabled&&!ComparisonConnected){e.Handled=true;connect.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Button.ClickEvent));}};
        Refresh();
    }
    CheckBox PairedSongsOption()
    {
        var automatic=new CheckBox{Tag="SendPairedSongs",Content=T("Отправлять вторую версию при создании пары PPTX",
            "Надсилати другу версію під час створення пари PPTX"),IsChecked=state.SendPairedSongs,Foreground=fg,Margin=new Thickness(3,8,3,6)};
        automatic.Click+=(_,_)=>{state.SendPairedSongs=automatic.IsChecked==true;Persist();};
        return automatic;
    }
}
