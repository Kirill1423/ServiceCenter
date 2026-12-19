// SPDX-License-Identifier: GPL-3.0-only
using System.Diagnostics;
using System.IO;
using System.Net.Http;
using System.Security.Cryptography;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using ServiceCenter.Updates;

namespace ServiceCenter;

public sealed partial class MainWindow
{
    readonly CancellationTokenSource updatesLife=new();
    CancellationTokenSource? updateJob;
    internal ReleaseFeed Updates {get;set;}=new();
    List<ReleaseItem> releases=[];
    bool checkingUpdates,fetchingSetup;
    DateTime? lastUpdateCheck;
    string updateFeedback="",transferText="";
    double transferPercent;
    ProcessStartInfo? preparedUpdater;
    Version InstalledVersion=>Version.Parse(BuildInfo.Version);
    string UpdatesRoot=>Path.Combine(store.DirectoryPath,"updates");
    void InitUpdates()
    {
        Closed+=(_,_)=>updatesLife.Cancel();
        if(!string.Equals(Path.GetFileName(Environment.ProcessPath),"ServiceCenter.exe",StringComparison.OrdinalIgnoreCase))return;
        Loaded+=async(_,_)=>{
            try
            {
                await Task.Delay(1200,updatesLife.Token);
                if(Environment.GetCommandLineArgs().Skip(1).Contains("--after-update"))
                    AppDialogs.Message(this,T("Что нового","Що нового")+" · "+BuildInfo.Version,
                        T(ReleaseIdentity.Russian,ReleaseIdentity.Ukrainian),state.Language=="uk");
                CleanOldHelpers();
                if(state.CheckUpdatesAtStartup&&Environment.GetEnvironmentVariable("SERVICECENTER_DATA")==null)
                    await CheckForUpdates();
            }
            catch(OperationCanceledException){}
        };
    }
    void CleanOldHelpers()
    {
        try
        {
            if(!Directory.Exists(UpdatesRoot))return;
            foreach(var child in new DirectoryInfo(UpdatesRoot).EnumerateDirectories())
            {
                if(!Guid.TryParseExact(child.Name,"N",out _)||child.Attributes.HasFlag(FileAttributes.ReparsePoint))continue;
                if(child.LastWriteTimeUtc>DateTime.UtcNow.AddDays(-7)&&!File.Exists(Path.Combine(child.FullName,"finished")))continue;
                foreach(var file in child.EnumerateFiles())
                    if(file.Name=="ServiceCenter.UpdateHost.exe"||file.Name=="release.signed"||file.Name=="finished"||
                       file.Name.StartsWith("ServiceCenter-Setup-")&&(file.Extension is ".part" or ".exe"))file.Delete();
                if(!child.EnumerateFileSystemInfos().Any())child.Delete();
            }
        }
        catch(Exception e)when(e is IOException or UnauthorizedAccessException){}
    }
    void UpdateIndicator()
    {
        var button=workspaceToolbar.Children.OfType<Button>().FirstOrDefault(x=>Equals(x.Tag,"WorkspaceMode:settings"));
        if(button==null)return;
        var upgrade=ReleaseFeed.Choose(releases,InstalledVersion,state.PreviewUpdates).Upgrade;
        string caption=T("Настройки","Налаштування");
        button.Content=caption;button.ToolTip=null;
        if(upgrade!=null)
        {
            var label=new StackPanel{Orientation=Orientation.Horizontal};
            label.Children.Add(new TextBlock{Text=caption,VerticalAlignment=VerticalAlignment.Center});
            label.Children.Add(new System.Windows.Shapes.Ellipse{Fill=new SolidColorBrush(Color.FromRgb(251,181,48)),
                Width=7,Height=7,Margin=new Thickness(6,0,0,0),Tag="UpdateAvailable"});
            button.Content=label;
            button.ToolTip=T("Доступно обновление · ","Доступне оновлення · ")+upgrade.Ticket.Number;
        }
        System.Windows.Automation.AutomationProperties.SetName(button,caption);
    }
    void RefreshUpdates()
    {
        if(closingWindow)return;
        UpdateIndicator();
        if(settingsForms.TryGetValue("updates",out var form))UpdateSettings(form);
    }
    internal async Task CheckForUpdates()
    {
        if(checkingUpdates||fetchingSetup||closingWindow)return;
        using var work=updateJob=CancellationTokenSource.CreateLinkedTokenSource(updatesLife.Token);
        checkingUpdates=true;updateFeedback="";RefreshUpdates();
        try
        {
            releases=await Task.Run(()=>Updates.Check(work.Token),work.Token);
            lastUpdateCheck=DateTime.Now;
        }
        catch(Exception ex){UpdateError(ex,work.IsCancellationRequested);}
        finally{checkingUpdates=false;updateJob=null;RefreshUpdates();}
    }
    void UpdateError(Exception error,bool cancelled)
    {
        updateFeedback=cancelled?T("Отменено.","Скасовано."):error switch{
            CryptographicException or InvalidDataException or FormatException or System.Text.Json.JsonException=>
                T("Не удалось подтвердить подлинность или целостность выпуска. Установка отменена.","Не вдалося підтвердити справжність або цілісність випуску. Встановлення скасовано."),
            HttpRequestException or OperationCanceledException=>T("GitHub недоступен. Проверьте интернет и повторите позже.","GitHub недоступний. Перевірте інтернет і повторіть пізніше.")+
                (error is HttpRequestException{StatusCode:{} status}?" · HTTP "+(int)status:""),
            _=>T("Обновление прервано. ","Оновлення перервано. ")+error.Message};
    }
    static string UpdateSize(long bytes)=>(bytes/1048576d).ToString("0.0")+" МБ";
    void UpdateSettings(StackPanel form)
    {
        form.Children.Clear();
        var (upgrade,previous)=ReleaseFeed.Choose(releases,InstalledVersion,state.PreviewUpdates);
        var busy=checkingUpdates||fetchingSetup;
        void Head(string text)=>form.Children.Add(new TextBlock{Text=text,Style=(Style)FindResource("SettingsHeading"),TextWrapping=TextWrapping.Wrap,Margin=new Thickness(3,12,3,6)});
        string Notes(ReleaseTicket r)=>T(r.Ru,r.Uk);
        var header=new WrapPanel();
        header.Children.Add(Text(T("Установлена версия ","Встановлено версію ")+BuildInfo.Version));
        var check=Button(T("Проверить обновления","Перевірити оновлення"),()=>_=CheckForUpdates());
        check.Tag="CheckUpdates";check.IsEnabled=!busy;header.Children.Add(check);
        form.Children.Add(header);
        if(lastUpdateCheck!=null)form.Children.Add(Text(T("Последняя проверка · ","Остання перевірка · ")+lastUpdateCheck.Value.ToString("g"),true));
        if(!string.IsNullOrEmpty(updateFeedback))form.Children.Add(Text(updateFeedback));
        if(busy)
        {
            var progress=new ProgressBar{Minimum=0,Maximum=100,Height=6,Value=transferPercent,
                IsIndeterminate=checkingUpdates||transferPercent==0,Foreground=accent,Margin=new Thickness(4)};
            form.Children.Add(progress);
            form.Children.Add(Text(checkingUpdates?T("Проверяю GitHub…","Перевіряю GitHub…"):transferText));
            var cancel=Button(T("Отмена","Скасувати"),()=>updateJob?.Cancel());cancel.Tag="CancelUpdate";form.Children.Add(cancel);
        }
        var auto=new CheckBox{Content=T("Проверять при запуске","Перевіряти під час запуску"),IsChecked=state.CheckUpdatesAtStartup,
            Margin=new Thickness(4,10,4,6),IsEnabled=!busy,Tag="StartupUpdateCheck"};
        auto.Click+=(_,_)=>{state.CheckUpdatesAtStartup=auto.IsChecked==true;Persist();};
        form.Children.Add(auto);
        form.Children.Add(Text(T("Канал обновлений","Канал оновлень")));
        var channels=new WrapPanel();
        foreach(var preview in new[]{false,true})
        {
            var channel=Button(preview?T("Стабильные и тестовые","Стабільні й тестові"):T("Стабильные","Стабільні"),
                ()=>{state.PreviewUpdates=preview;Persist();RefreshUpdates();});
            channel.IsEnabled=!busy;channel.Tag=preview?"PreviewChannel":"StableChannel";
            if(state.PreviewUpdates==preview)channel.Style=(Style)FindResource("AccentButton");
            channels.Children.Add(channel);
        }
        form.Children.Add(channels);
        form.Children.Add(Text(T("Установка запускается только вручную и только на этом ПК. Перед заменой сохраняется копия настроек и баз данных.",
            "Встановлення запускається лише вручну й лише на цьому ПК. Перед заміною зберігається копія налаштувань і баз даних."),true));
        void Offer(ReleaseItem item,bool back)
        {
            var value=item.Ticket;
            var title=(back?T("Вернуться к версии ","Повернутися до версії "):T("Скачать и установить ","Завантажити й встановити "))+value.Number;
            Head(value.Number+"   ·   "+(value.Preview?T("Тестовая","Тестова"):T("Стабильная","Стабільна"))+"   ·   "+UpdateSize(value.Size));
            form.Children.Add(Text(Notes(value)));
            var go=Button(title,()=>_=InstallRelease(item,back));
            go.IsEnabled=!busy;go.Tag=back?"RollbackVersion":"InstallVersion";
            if(!back)go.Style=(Style)FindResource("AccentButton");
            form.Children.Add(go);
        }
        if(upgrade!=null)Offer(upgrade,false);
        else if(lastUpdateCheck!=null&&!busy&&updateFeedback=="")
            form.Children.Add(Text(T("В выбранном канале нет более новой версии.","У вибраному каналі немає новішої версії.")));
        if(previous!=null)
        {
            Head(T("Откат программы","Повернення до попередньої версії"));
            form.Children.Add(Text(T("Установщик скачается заново. Текущие данные останутся на месте. Старая версия может не распознать новые настройки.",
                "Інсталятор завантажиться повторно. Поточні дані залишаться на місці. Стара версія може не розпізнати нові налаштування."),true));
            Offer(previous,true);
        }
        else if(lastUpdateCheck!=null)form.Children.Add(Text(T("Предыдущего подписанного выпуска пока нет.","Попереднього підписаного випуску ще немає."),true));
        Head(T("Что нового","Що нового"));
        form.Children.Add(Text(BuildInfo.Version+"\n"+T(ReleaseIdentity.Russian,ReleaseIdentity.Ukrainian)));
        foreach(var r in releases.Where(x=>x.Ticket.Version<InstalledVersion&&x!=previous&&(state.PreviewUpdates||!x.Ticket.Preview)))
        {
            var details=new Expander{Header=r.Ticket.Number,Content=Text(Notes(r.Ticket)),Margin=new Thickness(3,4,3,4),Foreground=fg};
            form.Children.Add(details);
        }
        form.Children.Add(Text("GitHub  ·  "+ReleaseIdentity.Repository,true));
    }
    async Task InstallRelease(ReleaseItem item,bool rollback)
    {
        if(checkingUpdates||fetchingSetup||closingWindow)return;
        if(componentJob!=null){updateFeedback=T("Дождитесь окончания загрузки компонента.","Дочекайтеся завершення завантаження компонента.");RefreshUpdates();return;}
        var release=item.Ticket;
        if(!AppDialogs.Confirm(this,(rollback?T("Вернуться к версии ","Повернутися до версії "):T("Обновить до ","Оновити до "))+release.Number+"?",
            UpdateSize(release.Size)+"\n"+T("После проверки файла будет создана резервная копия. Программа закроется, показ и музыка остановятся. После установки программа откроется снова.",
            "Після перевірки файлу буде створено резервну копію. Програма закриється, показ і музика зупиняться. Після встановлення програма відкриється знову."),()=>{},state.Language=="uk"))return;
        using var work=updateJob=CancellationTokenSource.CreateLinkedTokenSource(updatesLife.Token);
        string folder=Path.Combine(UpdatesRoot,Guid.NewGuid().ToString("N"));
        fetchingSetup=true;transferPercent=0;transferText=T("Подключаюсь к GitHub…","Підключаюсь до GitHub…");updateFeedback="";RefreshUpdates();
        try
        {
            var progress=new Progress<TransferStatus>(p=>{
                if(updateJob!=work||closingWindow)return;
                transferPercent=p.Done*100d/p.Total;
                transferText=transferPercent>=100?T("Проверяю подпись и файл…","Перевіряю підпис і файл…"):
                    $"{transferPercent:0}%   ·   {UpdateSize(p.Done)} / {UpdateSize(p.Total)}   ·   {UpdateSize((long)p.Speed)}/с   ·   ≈ {p.Remaining:hh\\:mm\\:ss}";
                RefreshUpdates();
            });
            var token=work.Token;
            var path=await Task.Run(()=>Updates.Download(item,folder,progress,token),token);
            token.ThrowIfCancellationRequested();
            if(closingWindow)return;
            if(!AppDialogs.Confirm(this,T("Установщик проверен","Інсталятор перевірено"),
                T("Закрыть программу и установить версию ","Закрити програму й встановити версію ")+release.Number+"?",
                ()=>{},state.Language=="uk"))return;
            if(!TryPersist())return;
            transferPercent=0;transferText=T("Сохраняю резервную копию…","Зберігаю резервну копію…");RefreshUpdates();
            await Task.Run(()=>UpdateBackup.Save(store.DirectoryPath,BuildInfo.Version,token),token);
            token.ThrowIfCancellationRequested();
            var updater=Path.Combine(folder,"ServiceCenter.UpdateHost.exe");
            File.Copy(Path.Combine(AppContext.BaseDirectory,"ServiceCenter.UpdateHost.exe"),updater);
            File.WriteAllText(Path.Combine(folder,"release.signed"),item.Packet);
            preparedUpdater=new ProcessStartInfo(updater){UseShellExecute=false,WorkingDirectory=folder,
                ArgumentList={Environment.ProcessId.ToString(),Environment.ProcessPath!,state.Language}};
            Close();
            if(!closingWindow)preparedUpdater=null;
        }
        catch(Exception e){preparedUpdater=null;UpdateError(e,work.IsCancellationRequested);}
        finally
        {
            if(preparedUpdater==null)
            {
                try{File.Delete(Path.Combine(folder,release.FileName));}catch(IOException){}catch(UnauthorizedAccessException){}
            }
            fetchingSetup=false;updateJob=null;RefreshUpdates();
        }
    }
}
