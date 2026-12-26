// SPDX-License-Identifier: GPL-3.0-only
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace ServiceCenter;
public sealed partial class MainWindow
{
    Window? serviceWindow;
    StackPanel? serviceList;
    TextBlock? serviceSummary,serviceScope,serviceFooter;
    Button? serviceRefresh;
    List<ServiceRow> displayedRows=[];
    readonly HashSet<string> expandedChecks=[];
    static SolidColorBrush ServiceColor(ServiceLevel level)=>new(level switch{
        ServiceLevel.Ready=>Color.FromRgb(80,219,166),
        ServiceLevel.Error=>Color.FromRgb(255,129,133),
        ServiceLevel.Attention=>Color.FromRgb(255,202,119),
        ServiceLevel.Waiting=>Color.FromRgb(91,198,255),
        _=>Color.FromRgb(157,175,197)
    });
    void ShowService()
    {
        if(recoveryPending||closingWindow)return;
        if(serviceWindow!=null){serviceWindow.WindowState=WindowState.Normal;serviceWindow.Activate();return;}
        var root=new DockPanel{Margin=new Thickness(20)};
        var heading=Text(ServiceRunning?T("Служение идёт","Служіння триває"):T("Подготовка к служению","Підготовка до служіння"));
        heading.Style=(Style)FindResource("SettingsHeading");
        serviceScope=Text("",true);
        serviceScope.Margin=new Thickness(1,1,0,10);
        serviceSummary=Text("");serviceSummary.FontWeight=FontWeights.SemiBold;
        serviceSummary.Margin=new Thickness(1,2,1,9);
        var head=new StackPanel{Children={heading,serviceScope,serviceSummary}};
        phoneGuard=Button("",()=>SetPhoneGuard(!state.PhoneLocked));phoneGuard.Tag="PhoneGuard";
        RefreshGuard();head.Children.Add(phoneGuard);
        DockPanel.SetDock(head,Dock.Top);root.Children.Add(head);
        serviceList=new StackPanel();
        displayedRows=[];expandedChecks.Clear();
        serviceFooter=Text("",true);serviceFooter.FontSize=12;
        var actions=new WrapPanel{HorizontalAlignment=HorizontalAlignment.Right};
        var back=Button(T("Закрыть","Закрити"),()=>serviceWindow?.Close());back.Tag="ServiceDismiss";
        serviceRefresh=Button(T("Проверить снова","Перевірити знову"),()=>{
            foreach(string path in ServiceFiles.Snapshot(state).Decks)
                if(!ServiceRunning&&Badge(path).State==PreparationState.Failed)SchedulePreparation(path);
            CheckService(true);
        });
        serviceRefresh.Tag="ServiceRefresh";
        var start=Button(ServiceRunning?T("Завершить служение","Завершити служіння"):T("Начать служение","Почати служіння"),()=>{
            if(ServiceRunning)
            {
                if(!AppDialogs.Confirm(serviceWindow!,T("Завершить служение?","Завершити служіння?"),
                    T("Защита от закрытия отключится. Очередь и показ останутся без изменений.",
                      "Захист від закриття вимкнеться. Черга та показ залишаться без змін."),()=>{},state.Language=="uk"))return;
                SetService(false);
            }
            else SetService(true);
            serviceWindow?.Close();
        });
        start.Tag=ServiceRunning?"EndService":"BeginService";
        start.Style=(Style)FindResource("AccentButton");
        actions.Children.Add(back);actions.Children.Add(serviceRefresh);actions.Children.Add(start);
        var bottom=new StackPanel{Margin=new Thickness(0,8,0,0),Children={serviceFooter,actions}};
        DockPanel.SetDock(bottom,Dock.Bottom);root.Children.Add(bottom);
        root.Children.Add(new ScrollViewer{Content=serviceList,VerticalScrollBarVisibility=ScrollBarVisibility.Auto,
            HorizontalScrollBarVisibility=ScrollBarVisibility.Disabled});
        var dialog=serviceWindow=TelegramDialog(T("Служение","Служіння"),root,745,720);
        dialog.Tag="ServicePanel";dialog.ShowInTaskbar=false;
        dialog.Height=Math.Min(dialog.Height,Math.Max(410,ActualHeight-35));
        dialog.Closed+=(_,_)=>{
            serviceWindow=null;serviceList=null;serviceSummary=null;serviceScope=null;serviceFooter=null;
            phoneGuard=null;serviceRefresh=null;displayedRows=[];
            if(!ServiceRunning)StopServiceChecks();
        };
        UpdatePreparation();dialog.Show();serviceTimer.Start();CheckService(true);
    }
    void RefreshServiceRows(ServiceFiles files)
    {
        var rows=ServiceRows(files);
        if(ServiceRunning)
        {
            var lost=new List<string>();
            foreach(var r in rows)
            {
                if(r.Level==ServiceLevel.Waiting)continue;
                if(lastLevels.TryGetValue(r.Id,out var previous)&&previous!=r.Level&&
                    (previous==ServiceLevel.Ready||r.Level==ServiceLevel.Error)&&r.Level!=ServiceLevel.Ready&&
                    (r.Level!=ServiceLevel.Idle||r.Id is "peer" or "model" or "speech" or "telegram"))
                    lost.Add(r.Title+" · "+r.Summary);
                lastLevels[r.Id]=r.Level;
            }
            if(lost.Count!=0)RecordWarning(string.Join("\n",lost));
            if(lost.Count!=0)ShowNotice(NoticeLevel.Warning,T("Проверьте служение","Перевірте служіння"),
                string.Join("\n",lost),actionLabel:T("Подробнее","Докладніше"),action:ShowService);
        }
        if(serviceWindow==null)return;
        serviceScope!.Text=state.PlanMode?T("Сценарий · ","Сценарій · ")+(ServicePlans.Active(state)?.Name??"—"):
            T("Очередь песен · ","Черга пісень · ")+state.SongQueue.Count;
        serviceFooter!.Text=ServiceRunning?
            T("Защита включена. Автосохранение каждые 15 секунд. Фоновая подготовка приостановлена.",
              "Захист увімкнено. Автозбереження кожні 15 секунд. Фонову підготовку призупинено."):
            T("Нажмите на строку для подробностей. Старт не меняет показ и не запускает воспроизведение.",
              "Натисніть рядок для подробиць. Початок не змінює показ і не запускає відтворення.");
        serviceRefresh!.IsEnabled=serviceCheck==null;
        int ok=rows.Count(r=>r.Level==ServiceLevel.Ready),warnings=rows.Count(r=>r.Level is ServiceLevel.Error or ServiceLevel.Attention);
        serviceSummary!.Text=T("Готово  ","Готово  ")+ok+T("     Проверить  ","     Перевірити  ")+warnings+
            T("     Нет данных  ","     Немає даних  ")+rows.Count(r=>r.Level==ServiceLevel.Idle)+
            (serviceCheck!=null?T("     Проверяю…","     Перевіряю…"):"");
        if(displayedRows.SequenceEqual(rows))return;
        displayedRows=rows;
        serviceList!.Children.Clear();
        foreach(var row in rows)serviceList.Children.Add(ServiceLine(row));
    }
    UIElement ServiceLine(ServiceRow row)
    {
        var stack=new StackPanel();
        var color=ServiceColor(row.Level);
        var button=Button("",()=>{});button.Style=(Style)FindResource("TitleCommand");
        button.HorizontalContentAlignment=HorizontalAlignment.Stretch;
        button.Tag="ServiceRow:"+row.Id;button.Margin=new Thickness(1);button.Padding=new Thickness(9,8,8,8);
        var line=new Grid();
        line.ColumnDefinitions.Add(new(){Width=new GridLength(23)});
        line.ColumnDefinitions.Add(new(){Width=new GridLength(9,GridUnitType.Star)});
        line.ColumnDefinitions.Add(new(){Width=new GridLength(11,GridUnitType.Star)});
        line.ColumnDefinitions.Add(new(){Width=new GridLength(19)});
        var symbol=new TextBlock{Text=row.Level switch{ServiceLevel.Error=>"!",ServiceLevel.Ready=>"✓",ServiceLevel.Attention=>"!",ServiceLevel.Waiting=>"…",_=>"–"},
            Foreground=color,FontWeight=FontWeights.Bold,VerticalAlignment=VerticalAlignment.Center};
        line.Children.Add(symbol);
        var title=Text(row.Title);title.Margin=new Thickness(1,1,6,1);title.FontWeight=FontWeights.SemiBold;
        title.VerticalAlignment=VerticalAlignment.Center;Grid.SetColumn(title,1);line.Children.Add(title);
        var summary=Text(row.Summary);summary.Margin=new Thickness(0,1,9,1);
        summary.Foreground=color;summary.HorizontalAlignment=HorizontalAlignment.Right;summary.VerticalAlignment=VerticalAlignment.Center;
        Grid.SetColumn(summary,2);line.Children.Add(summary);
        var arrow=Text("",true);arrow.Margin=new Thickness(0);arrow.VerticalAlignment=VerticalAlignment.Center;
        Grid.SetColumn(arrow,3);line.Children.Add(arrow);
        button.Content=line;stack.Children.Add(button);
        var details=new StackPanel{Margin=new Thickness(30,1,12,9)};
        if(row.Details!="")details.Children.Add(Text(row.Details,true));
        if(row.Settings!=null)
        {
            var settings=Compact(row.Settings=="compare"?T("Сравнить песни","Порівняти пісні"):T("Настройки","Налаштування"),row.Title,()=>{
                serviceWindow?.Close();
                if(row.Settings=="compare")OpenComparison();
                else {Settings();SelectSettingsCategory(row.Settings);}
            });
            settings.HorizontalAlignment=HorizontalAlignment.Left;details.Children.Add(settings);
        }
        stack.Children.Add(details);
        bool available=details.Children.Count>0;
        void Expand(bool show)
        {
            if(show)expandedChecks.Add(row.Id);else expandedChecks.Remove(row.Id);
            arrow.Text=!available?"":show?"⌃":"⌄";details.Visibility=show?Visibility.Visible:Visibility.Collapsed;
        }
        button.IsHitTestVisible=button.Focusable=available;
        button.Click+=(_,_)=>Expand(!expandedChecks.Contains(row.Id));
        Expand(available&&expandedChecks.Contains(row.Id));
        return new Border{Child=stack,CornerRadius=new CornerRadius(7),Background=surface,Margin=new Thickness(0,0,3,4)};
    }
}
