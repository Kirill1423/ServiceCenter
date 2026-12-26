// SPDX-License-Identifier: GPL-3.0-only
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;

namespace ServiceCenter;

public sealed partial class MainWindow
{
    Button? serviceButton;
    readonly DispatcherTimer serviceTimer=new(){Interval=TimeSpan.FromSeconds(2)};
    bool recoveryPending,confirmingClose;
    bool ServiceRunning=>state.ServiceActive&&!recoveryPending;
    long serviceSaveAt;
    PresenterDocument? stagedDocument;
    MaterialItem? stagedPreview;
    string? resumeFile;
    int resumeSlide;
    void InitService()
    {
        recoveryPending=store.Recovered&&state.ServiceActive;
        if(!recoveryPending)state.ServiceActive=false;
        serviceTimer.Tick+=(_,_)=>{
            if(closingWindow)return;
            if(ServiceRunning&&Environment.TickCount64>=serviceSaveAt)
            {
                serviceSaveAt=Environment.TickCount64+15000;
                TryPersist();
            }
            if(ServiceRunning&&phoneBot is {Ready:true} bot)
                bot.Observe(computerPair is {Saved:true}?computerOnline:null,state.PhoneLocked,state.OutputDevice!=""?outputDeviceLost:null,
                    computerOnline?peerPhone?.Locked:null,computerOnline?peerPhone?.DisplayLost:null);
            CheckService();
        };
        Closed+=(_,_)=>{serviceTimer.Stop();serviceCheck?.Cancel();};
    }
    void UpdateServiceButton()
    {
        if(serviceButton==null)return;
        serviceButton.Content=ServiceRunning?T("● Служение","● Служіння"):T("Служение","Служіння");
        serviceButton.ToolTip=ServiceRunning?T("Проверки и завершение служения","Перевірки та завершення служіння"):
            T("Подготовка к служению","Підготовка до служіння");
        serviceButton.Style=(Style)FindResource(ServiceRunning?"ActiveTitleCommand":"TitleCommand");
    }
    void SetService(bool active)
    {
        if(active==ServiceRunning)return;
        if(active)
        {
            modelJob?.Cancel();
            ClearChatNotices();
            if(auditBusy){auditStop?.Cancel();status.Text=T("Проверка библиотеки остановлена","Перевірку бібліотеки зупинено");}
            serviceSaveAt=Environment.TickCount64+15000;
        }
        CancelPhoneWork();phoneTicket=Guid.NewGuid();state.ServiceActive=active;
        if(!active)StopPhoneBot();else refreshBotPanel?.Invoke();
        library.PauseIndexing(active);preparation?.Pause(active);
        if(!active)
        {
            ClearServiceCheckpoint();UpdatePreparation();ResetTelegramRetry();
        }
        UpdateServiceButton();
        AddHistory(active?T("Служение начато","Служіння розпочато"):T("Служение завершено","Служіння завершено"));
        Persist();
        if(active)
        {
            serviceTimer.Start();CheckService(true);
            status.Text=T("Идёт служение · защита включена","Триває служіння · захист увімкнено");
        }
        else if(serviceWindow==null)StopServiceChecks();
    }
    void ClearServiceCheckpoint()
    {
        state.ServiceActive=false;state.ServiceSlide=state.ServiceSlideCount=0;
        state.ServiceTitle=null;state.ServicePreview=null;state.ServiceSavedUtc=default;
    }
    void CaptureService()
    {
        if(!ServiceRunning||resumeFile!=null)return;
        state.ServiceSavedUtc=DateTime.UtcNow;
        state.ServiceSlideCount=presenterDocument?.Slides.Count??0;
        state.ServiceSlide=state.ServiceSlideCount>0?previewSlide:0;
        state.ServiceTitle=presentationTitle;
        state.ServicePreview=presenterDocument!=null&&stagedDocument==presenterDocument?stagedPreview:null;
    }
    void RememberStage(MaterialItem item)
    {
        stagedDocument=presenterDocument;stagedPreview=ServicePlans.Copy(item);
    }
    int RestoredSlide(string path,int count)
    {
        bool restore=string.Equals(path,resumeFile,StringComparison.OrdinalIgnoreCase);
        resumeFile=null;stagedDocument=null;stagedPreview=null;
        return restore?Math.Clamp(resumeSlide,0,Math.Max(0,count-1)):0;
    }
    void RestoreWorkspace()
    {
        if(recoveryPending)
        {
            Dispatcher.BeginInvoke(DispatcherPriority.ApplicationIdle,new Action(OfferRecovery));
            return;
        }
        if(state.BiblePreviewActive)RestoreBiblePreview();
        else if(state.OpenSong!=null)OpenPresenter(state.OpenSong);
    }
    void OfferRecovery()
    {
        if(!recoveryPending||closingWindow)return;
        string name=state.PlanMode?ServicePlans.Active(state)?.Name??"":"";
        string time=state.ServiceSavedUtc==default?"—":state.ServiceSavedUtc.ToLocalTime().ToString("dd.MM  HH:mm:ss");
        var heading=Text(name==""?T("Незавершённое служение","Незавершене служіння"):name);
        heading.Style=(Style)FindResource("SettingsHeading");
        var panel=Stack(heading,Text(T("Сохранено · ","Збережено · ")+time,true));
        if(state.ServiceTitle is {} title)
            panel.Children.Add(Text(title+"   ·   "+(state.ServiceSlide+1)+" / "+state.ServiceSlideCount));
        if(state.PlanMode&&ServicePlans.Active(state) is {} plan&&ServicePlans.Current(plan) is {} step)
            panel.Children.Add(Text(T("Пункт · ","Пункт · ")+step.Title));
        panel.Children.Add(Text(T("Песен в очереди · ","Пісень у черзі · ")+state.SongQueue.Count));
        panel.Children.Add(Text(T("При восстановлении откроется предпросмотр. Проектор останется на фоне, музыка и видео будут остановлены. Новый сеанс сохранит списки и сбросит отметки текущего сценария.",
            "Після відновлення відкриється перегляд. Проєктор залишиться на тлі, музика й відео не запустяться. Новий сеанс збереже списки та скине позначки поточного сценарію."),true));
        var dialog=TelegramDialog(T("Восстановление служения","Відновлення служіння"),new ScrollViewer{Content=panel,
            VerticalScrollBarVisibility=ScrollBarVisibility.Auto,HorizontalScrollBarVisibility=ScrollBarVisibility.Disabled},530,410);
        dialog.Tag="ServiceRecovery";
        var restore=Button(T("Восстановить","Відновити"),()=>dialog.DialogResult=true);
        restore.Style=(Style)FindResource("AccentButton");restore.Tag="RestoreService";restore.IsDefault=true;
        bool explicitReset=false;
        var fresh=Button(T("Начать заново","Почати спочатку"),()=>{explicitReset=true;dialog.DialogResult=false;});
        fresh.Tag="FreshService";
        panel.Children.Add(new WrapPanel{Children={restore,fresh}});
        bool resume=dialog.ShowDialog()==true;
        if(!closingWindow)RecoverService(resume,explicitReset&&!resume);
    }
    void RecoverService(bool resume,bool reset)
    {
        var item=state.ServicePreview;resumeSlide=state.ServiceSlide;
        recoveryPending=false;state.ServiceActive=false;
        if(reset)
        {
            state.OpenSong=null;state.BiblePreviewActive=false;
            if(state.PlanMode&&ServicePlans.Active(state) is {} plan){ServicePlans.Reset(plan);selectedStep=null;RefreshPlan(persist:false);}
            ClearServiceCheckpoint();Presenter();Persist();return;
        }
        var song=state.OpenSong;
        bool biblePreview=state.BiblePreviewActive;
        if(song!=null&&File.Exists(song))resumeFile=song;
        if(resume)SetService(true);else ClearServiceCheckpoint();
        try
        {
            if(song!=null)OpenPresenter(song);
            else
            {
                if(item?.Kind is MaterialKind.Picture or MaterialKind.Announcement or MaterialKind.Scripture)
                    PreviewPlanMaterial(item,true);
                else if(biblePreview)RestoreBiblePreview();
                if(presenterDocument is {Slides.Count:>0} document)
                {
                    previewSlide=Math.Clamp(resumeSlide,0,document.Slides.Count-1);
                    UpdatePresenterSlide();
                }
            }
        }
        catch(Exception ex){ReportError(T("Не удалось восстановить предпросмотр","Не вдалося відновити перегляд"),ex);}
        Persist();
    }
    bool ConfirmServiceClose()
    {
        if(confirmingClose)return false;
        confirmingClose=true;
        try
        {
            return AppDialogs.Confirm(this,T("Завершить служение и закрыть программу?","Завершити служіння й закрити програму?"),
                T("Показ на проекторе закроется. Очередь и сценарий сохранятся.","Показ на проєкторі закриється. Черга та сценарій збережуться."),
                ()=>{},state.Language=="uk");
        }
        finally{confirmingClose=false;}
    }
}
