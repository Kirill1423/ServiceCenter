// SPDX-License-Identifier: GPL-3.0-only
using System.Windows;
using System.Windows.Controls;

namespace ServiceCenter;

public sealed partial class MainWindow
{
    TextBlock? computerSummary;

    void RefreshComputerSummary()
    {
        if(computerSummary!=null)computerSummary.Text=state.ComputerName+"   ·   "+ComputerSetup.From(state).RoleTitle;
    }
    void AddComputerSetup(StackPanel form)
    {
        form.Children.Add(Text(T("Этот компьютер","Цей комп’ютер")));
        computerSummary=Text("",true);
        RefreshComputerSummary();
        form.Children.Add(computerSummary);
        var launch=Button(T("Мастер первоначальной настройки","Майстер початкового налаштування"),OpenComputerSetup);
        launch.Tag="OpenComputerSetup";form.Children.Add(launch);
    }
    bool CanConfigureComputer()=>!closingWindow&&!ServiceRunning&&!recoveryPending&&videoScreen==null&&output?.Live!=true&&
        !ComputerMode&&!ComparisonConnected&&comparisonConnecting==null&&!fetchingSetup;

    void OpenComputerSetup()
    {
        if(ComputerMode)
        {
            SelectSettingsCategory("computers");
            ShowNotice(NoticeLevel.Warning,T("Компьютер привязан","Комп’ютер прив’язано"),
                T("Для смены роли сначала отмените подключение или удалите привязку.","Щоб змінити роль, спершу скасуйте підключення або видаліть прив’язку."));
            return;
        }
        if(!CanConfigureComputer())
        {
            ShowNotice(NoticeLevel.Warning,T("Настройка временно недоступна","Налаштування тимчасово недоступне"),
                T("Завершите показ, служение, обмен песнями или загрузку обновления.",
                  "Завершіть показ, служіння, обмін піснями або завантаження оновлення."));
            return;
        }
        var before=ComputerSetup.From(state);
        var wizard=new SetupWizard(state,false,OutputDisplays,async chosen=>{
            var document=presenterDocument;
            if(chosen.Profile.Id!=before.Profile.Id&&document!=null&&!state.BiblePreviewActive)
                await PrepareSongStyle(document,chosen.Profile,preparationLifetime.Token);
            if(!CanConfigureComputer()||document!=presenterDocument)
                throw new InvalidOperationException(T("Рабочее состояние изменилось. Повторите настройку.","Робочий стан змінився. Повторіть налаштування."));
            Capture();
            chosen.Save(state,store);
        }){Owner=this};
        if(wizard.ShowDialog()!=true)return;
        try
        {
            if(!before.Folders.SequenceEqual(state.Roots,StringComparer.OrdinalIgnoreCase))library.SetRoots(state.Roots);
            if(before.Profile.Id!=state.ProjectionProfileId)RefreshProjection(state.ActiveProjection);
            if(before.Device!=state.OutputDevice||before.Automatic!=state.AutoSelectOutput)
            {
                var screen=ComputerSetup.ResolveDisplay(state,OutputDisplays());
                outputDeviceLost=false;lastDisplay=screen;
                if(screen!=null)state.OutputDevice=screen.Device;
                var image=OutputBackground();
                output!.Configure(screen,state.OutputColor,image);
                if(screen!=null)output.Start(screen,state.OutputColor,image);
            }
            if(before.Language!=state.Language)
            {
                Build();
                Title=T("Центр служения","Центр служіння")+" · "+BuildInfo.Version;
            }
            Settings();
            AddHistory(T("Настроен компьютер","Налаштовано комп’ютер")+" · "+state.ComputerName);
            ShowNotice(NoticeLevel.Success,T("Настройки сохранены","Налаштування збережено"),ComputerSetup.From(state).RoleTitle);
        }
        catch(Exception ex){ReportError(T("Не удалось применить настройки","Не вдалося застосувати налаштування"),ex);}
    }
}
