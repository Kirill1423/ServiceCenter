using System.Net;
using System.Net.NetworkInformation;
using System.Windows;
using System.Windows.Controls;
using ServiceCenter.Assistant;
using ServiceCenter.Speech;

namespace ServiceCenter;

public sealed partial class MainWindow
{
    readonly CancellationTokenSource assistantLife=new();
    ModelRelay? assistantRelay;
    string? assistantPair;
    string AssistantName=>"J.A.R.V.I.S.";
    void AssistantPreferences(){Settings();SelectSettingsCategory("assistant");}
    Task<string> AskModel(Turn[] turns,CancellationToken token)=>WaitingForModel?throw new InvalidOperationException(T("Джарвис на втором ПК недоступен.","Джарвіс на другому ПК недоступний.")):assistantPair==null
        ?TrialModel(state.AssistantModel).Ask(turns,token):ModelRelay.Ask(assistantPair,turns,token);

    void AssistantSettings(StackPanel form)
    {
        var hints=new CheckBox{Margin=new Thickness(4,8,4,8),Tag="AssistantHints",IsChecked=state.VerseSuggestions,
            Content=T("Подсказывать стихи по субтитрам","Підказувати вірші за субтитрами")};
        hints.Click+=(_,_)=>{state.VerseSuggestions=hints.IsChecked==true;Persist();speechRevision=-1;RefreshSpeech();};
        form.Children.Add(hints);
        form.Children.Add(Text(T("Поиск ссылок и цитат идёт локально по выбранному переводу. Нажмите на подсказку для предпросмотра. Кнопка со счётчиком переключает варианты. Для показа нажмите «На экран».",
            "Пошук посилань і цитат відбувається локально за обраним перекладом. Натисніть підказку для перегляду. Кнопка з лічильником перемикає варіанти. Для показу натисніть «На екран»."),true));
        void Heading(string title)=>form.Children.Add(new TextBlock{Text=title,Style=(Style)FindResource("SectionHeading"),Margin=new Thickness(3,16,3,6)});
        Heading(T("Джарвис · Telegram-бот","Джарвіс · Telegram-бот"));
        BotSettings(form);
        Heading(T("Джарвис · история и память","Джарвіс · історія та пам’ять"));
        form.Children.Add(Text(T("Чат сохраняется в профиле Windows. Роли и предпочтения меняйте в памяти или командой «Запомни…».",
            "Чат зберігається в профілі Windows. Ролі й уподобання змінюйте в пам’яті або командою «Запам’ятай…»."),true));
        form.Children.Add(new WrapPanel{Children={Button(T("Память Джарвиса","Пам’ять Джарвіса"),MemoryDialog),Button(T("Очистить историю","Очистити історію"),ClearAssistant)}});
        Heading(T("Модель на этом компьютере","Модель на цьому комп’ютері"));
        form.Children.Add(Button(T("Управление компонентами","Керування компонентами"),()=>SelectSettingsCategory("components")));
        var current=Text("");
        form.Children.Add(current);
        var options=new WrapPanel();form.Children.Add(options);
        var model=new TextBox{Tag="AssistantModel",MaxLength=90,Text=state.AssistantModel,Margin=new Thickness(3)};
        form.Children.Add(model);
        var info=Text("");info.Tag="ModelStatus";info.Visibility=Visibility.Collapsed;
        var local=new WrapPanel();form.Children.Add(local);
        form.Children.Add(info);
        form.Children.Add(Text(T("Для загрузки запустите Ollama. Можно вписать имя другой установленной модели. Чтобы сменить модель, нажмите «Применить».",
            "Для завантаження запустіть Ollama. Можна вписати назву іншої встановленої моделі. Щоб змінити модель, натисніть «Застосувати»."),true));
        Heading(T("Сравнение моделей на этом ПК","Порівняння моделей на цьому ПК"));
        form.Children.Add(Text(T("11 заданий на русском и украинском. Используются только тестовые данные. Для проверки под нагрузкой включите распознавание речи до запуска.",
            "11 завдань російською й українською. Використовуються лише тестові дані. Для перевірки під навантаженням увімкніть розпізнавання мовлення до запуску."),true));
        var bench=new WrapPanel();form.Children.Add(bench);
        var feedback=Text("");feedback.Visibility=Visibility.Collapsed;form.Children.Add(feedback);
        var stop=Button(T("Остановить","Зупинити"),()=>modelJob?.Cancel());stop.Visibility=Visibility.Collapsed;
        bench.Children.Add(stop);
        var report=new StackPanel{Tag="ModelReport"};form.Children.Add(report);DrawReports(report);
        int networkStart=form.Children.Count;
        Heading(T("Доступ со второго компьютера","Доступ із другого комп’ютера"));
        var shared=new CheckBox{Content=T("Разрешить общий чат и память по коду","Дозволити спільний чат і пам’ять за кодом"),
            Margin=new Thickness(3,8,3,8),IsChecked=assistantRelay==null||shareJournalActive};
        form.Children.Add(shared);
        form.Children.Add(Text(T("С этим разрешением обладатель кода видит и может менять историю и записи памяти. Команды выполняются на ПК отправителя.",
            "З цим дозволом власник коду бачить і може змінювати історію та записи пам’яті. Команди виконуються на ПК відправника."),true));
        form.Children.Add(Text(T("Только на ПК с моделью. Выберите адрес локальной сети. Адрес 127.0.0.1 доступен только на этом ПК.",
            "Лише на ПК з моделлю. Виберіть адресу локальної мережі. Адреса 127.0.0.1 доступна тільки на цьому ПК."),true));
        var ips=new List<string>{"127.0.0.1"};
        foreach(var ni in NetworkInterface.GetAllNetworkInterfaces().Where(n=>n.OperationalStatus==OperationalStatus.Up))
            foreach(var ip in ni.GetIPProperties().UnicastAddresses)
                if(ip.Address.AddressFamily==System.Net.Sockets.AddressFamily.InterNetwork&&SpeechPairing.LocalAddress(ip.Address)&&!ips.Contains(ip.Address.ToString()))ips.Add(ip.Address.ToString());
        var address=new ComboBox{ItemsSource=ips,SelectedItem=ips.Contains(state.AssistantAddress)?state.AssistantAddress:ips[0],Margin=new Thickness(3),MinWidth=155};
        var port=new TextBox{Text=state.AssistantPort.ToString(),MinWidth=76,MaxLength=5,Margin=new Thickness(3),ToolTip=T("Порт","Порт")};
        form.Children.Add(new WrapPanel{Children={address,port}});
        var ownCode=new TextBox{IsReadOnly=true,TextWrapping=TextWrapping.Wrap,Margin=new Thickness(3)};
        var share=new WrapPanel();form.Children.Add(share);form.Children.Add(ownCode);
        var hostInfo=Text("");form.Children.Add(hostInfo);
        Heading(T("Подключиться к модели на другом ПК","Під’єднатися до моделі на іншому ПК"));
        form.Children.Add(Text(T("На компьютер с моделью передаются вопросы, контекст, выбранные материалы и вложения. При разрешённом общем чате откроется его история. Личная история останется на этом ПК.",
            "На комп’ютер із моделлю передаються питання, контекст, обрані матеріали та вкладення. Коли спільний чат дозволений, відкриється його історія. Особиста історія залишиться на цьому ПК."),true));
        var code=new TextBox{MaxLength=1024,Tag="ModelPairCode",Margin=new Thickness(3),TextWrapping=TextWrapping.Wrap};
        form.Children.Add(code);
        var remote=new WrapPanel();form.Children.Add(remote);
        var remoteInfo=Text("");form.Children.Add(remoteInfo);
        bool busy=false;
        void Refresh()
        {
            bool sharing=assistantRelay!=null,paired=assistantPair!=null;
            current.Text=paired?T("Используется второй компьютер","Використовується другий комп’ютер"):
                T("Сейчас выбрана  ·  ","Зараз вибрано  ·  ")+state.AssistantModel;
            options.IsEnabled=model.IsEnabled=local.IsEnabled=!paired&&!busy&&!sharing;
            foreach(Button b in bench.Children)if(b!=stop)b.IsEnabled=local.IsEnabled;
            address.IsEnabled=port.IsEnabled=!sharing&&!busy&&!paired;
            shared.IsEnabled=address.IsEnabled;
            share.IsEnabled=!busy&&!paired;
            remote.IsEnabled=!sharing&&!busy;code.IsEnabled=!paired&&!sharing&&!busy;
            ownCode.Visibility=sharing?Visibility.Visible:Visibility.Collapsed;ownCode.Text=assistantRelay?.Code??"";
            foreach(Button b in share.Children)b.Visibility=(b.Tag is "StartRelay")==!sharing?Visibility.Visible:Visibility.Collapsed;
            foreach(Button b in remote.Children)b.Visibility=(b.Tag is "PairModel")==!paired?Visibility.Visible:Visibility.Collapsed;
            RefreshAssistant();
        }
        async void Run(TextBlock target,Func<Task<string>> action)
        {
            if(busy||modelJob!=null||componentJob!=null)return;busy=true;Refresh();target.Text=T("Проверяю…","Перевіряю…");
            target.Visibility=Visibility.Visible;
            try{target.Text=await action();}
            catch(OperationCanceledException){target.Text=T("Операция прервана","Операцію перервано");}
            catch(Exception ex){target.Text=ex.Message;}
            finally{if(target.Text=="")target.Visibility=Visibility.Collapsed;busy=false;Refresh();}
        }
        LocalModel Save()
        {
            var choice=new LocalModel(model.Text.Trim());
            if(choice.Name!=state.AssistantModel)dialogTurns.Clear();
            state.AssistantModel=choice.Name;Persist();return choice;
        }
        async Task<string> Work(Func<CancellationToken,Task<string>> action)
        {
            if(ServiceRunning||assistantWork!=null) return T("Завершите служение или текущий запрос перед запуском.","Завершіть служіння або поточний запит перед запуском.");
            using var work=modelJob=CancellationTokenSource.CreateLinkedTokenSource(assistantLife.Token);
            void Leave(object sender,RoutedEventArgs args)=>work.Cancel();
            form.Unloaded+=Leave;
            stop.Visibility=Visibility.Visible;
            try{return await action(work.Token);}
            finally{form.Unloaded-=Leave;modelJob=null;stop.Visibility=Visibility.Collapsed;}
        }
        var apply=Button(T("Применить","Застосувати"),()=>Run(info,async()=>
        {
            if(ServiceRunning||assistantWork!=null)return T("Смените модель после служения или текущего запроса.","Змініть модель після служіння або поточного запиту.");
            await TrialModel(model.Text.Trim()).Ask([],assistantLife.Token);
            if(ServiceRunning||assistantWork!=null)throw new OperationCanceledException();
            return T("Выбрано · ","Вибрано · ")+Save().Name;
        }));
        apply.Tag="UseModel";apply.Style=(Style)FindResource("AccentButton");local.Children.Add(apply);
        local.Children.Add(Button(T("Проверить модель","Перевірити модель"),()=>Run(info,async()=>T("Установлена · ","Встановлено · ")+await TrialModel(model.Text.Trim()).Ask([],assistantLife.Token))));
        var pull=Button("",()=>Run(info,()=>Work(async token=>
        {
            var choice=TrialModel(model.Text.Trim());
            info.Text=T("Загружаю по частям…","Завантажую частинами…");
            await choice.Download(part=>info.Text=choice.Name+T(" · часть "," · частина ")+part,token);
            return T("Загружено · ","Завантажено · ")+choice.Name;
        })));
        pull.Tag="DownloadModel";local.Children.Add(pull);
        foreach(var (name,label) in new[]{(LocalModel.Large,"Qwen3.5 · 9B"),(LocalModel.Small,"Qwen3.5 · 4B"),(LocalModel.Legacy,"Qwen3 · 1.7B")})
        {
            var pick=Button(label,()=>{model.Text=name;info.Text="";});
            pick.Tag=name;options.Children.Add(pick);
        }
        void Choose()
        {
            string name=model.Text.Trim();
            foreach(Button b in options.Children)b.Style=(Style)FindResource(Equals(b.Tag,name)?"AccentButton":typeof(Button));
            pull.Visibility=LocalModel.Candidate(name)||name==LocalModel.Legacy?Visibility.Visible:Visibility.Collapsed;
            pull.Content=T("Загрузить · ≈ ","Завантажити · ≈ ")+(name switch{LocalModel.Large=>"6,6",LocalModel.Small=>"3,3",_=>"1,4"})+" ГБ";
        }
        model.TextChanged+=(_,_)=>Choose();Choose();
        var test=Button(T("Сравнить установленные модели","Порівняти встановлені моделі"),()=>
            Run(feedback,()=>Work(token=>CompareModels(feedback,report,token))));
        test.Tag="TestModels";bench.Children.Insert(0,test);
        var start=Button(T("Открыть доступ","Відкрити доступ"),()=>Run(hostInfo,async()=>
        {
            var choice=Save();
            if(!int.TryParse(port.Text,out int n)||n is <1024 or >65535||n==state.SpeechPort||n==state.ComparisonPort)
                throw new ArgumentException(T("Выберите отдельный порт 1024–65535.","Оберіть окремий порт 1024–65535."));
            var ip=IPAddress.Parse((string)address.SelectedItem);
            await choice.Ask([],assistantLife.Token);assistantLife.Token.ThrowIfCancellationRequested();
            assistantRelay=new ModelRelay(ip,n,choice,shared.IsChecked==true?jarvisJournal:null);shareJournalActive=shared.IsChecked==true;state.AssistantAddress=ip.ToString();state.AssistantPort=n;Persist();
            return T("Доступ открыт. Передайте код только оператору.","Доступ відкрито. Передайте код лише оператору.");
        }));start.Tag="StartRelay";share.Children.Add(start);
        share.Children.Add(Button(T("Копировать код","Копіювати код"),()=>Run(hostInfo,()=>
        {Clipboard.SetText(ownCode.Text);return Task.FromResult(T("Код скопирован","Код скопійовано"));})));
        share.Children.Add(Button(T("Закрыть доступ","Закрити доступ"),()=>Run(hostInfo,async()=>
        {if(assistantRelay!=null)await assistantRelay.DisposeAsync();assistantRelay=null;shareJournalActive=false;return T("Доступ закрыт","Доступ закрито");})));
        var pair=Button(T("Подключиться","Під’єднатися"),()=>Run(remoteInfo,async()=>
        {
            string input=code.Text.Trim();
            if(assistantWork!=null||conversations.Count!=0)throw new InvalidOperationException(T("Завершите поручения.","Завершіть доручення."));
            var server=await ModelRelay.Probe(input,assistantLife.Token);
            var page=server.Shared?await ModelRelay.Sync(input,new("read"),assistantLife.Token):null;
            assistantLife.Token.ThrowIfCancellationRequested();
            if(assistantWork!=null||conversations.Count!=0)throw new InvalidOperationException(T("Завершите поручения.","Завершіть доручення."));
            assistantPair=input;sharedPair=server.Shared?input:null;code.Clear();LoadConversation(page??jarvisJournal.Read());
            return T("Подключено · ","Під’єднано · ")+server.Model;
        }));pair.Tag="PairModel";remote.Children.Add(pair);
        remote.Children.Add(Button(T("Отключиться","Від’єднатися"),()=>Run(remoteInfo,()=>
        {if(assistantWork!=null||conversations.Count!=0||!pendingJournal.IsCompleted)throw new InvalidOperationException(T("Завершите поручения.","Завершіть доручення."));
         assistantPair=sharedPair=null;LoadConversation(jarvisJournal.Read());return Task.FromResult(T("Отключено","Від’єднано"));})));
        if(assistantPair!=null)remoteInfo.Text=T("Подключено к другому ПК","Під’єднано до іншого ПК");
        Refresh();
        if(ComputerMode){form.Children.RemoveRange(networkStart,form.Children.Count-networkStart);LinkShortcut(form);}
    }
}
