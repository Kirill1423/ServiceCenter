// SPDX-License-Identifier: GPL-3.0-only
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using Microsoft.Win32;
using ServiceCenter.Maintenance;

namespace ServiceCenter;
public sealed partial class MainWindow
{
    LibraryAudit? auditReport;
    CancellationTokenSource? auditStop;
    Task? auditTask;
    Action<bool>? auditRefresh;
    string auditStatus="";
    bool auditBusy;
    double auditProgress;
    DateTime auditTime;
    async Task CheckLibrary()
    {
        if(auditBusy)return;
        if(ServiceRunning){ShowNotice(NoticeLevel.Warning,T("Проверка библиотеки приостановлена до конца служения","Перевірку бібліотеки призупинено до кінця служіння"));return;}
        using var stop=auditStop=CancellationTokenSource.CreateLinkedTokenSource(preparationLifetime.Token);
        var token=stop.Token;
        auditBusy=true;auditProgress=0;
        auditStatus=T("Обновляю список файлов…","Оновлюю перелік файлів…");
        auditRefresh?.Invoke(false);
        try
        {
            var tracks=BindingInfo.Snapshot(state);
            var meter=new Progress<AuditStatus>(p=>{
                if(auditStop!=stop||closingWindow)return;
                auditProgress=p.Count==0?0:p.Done/(double)p.Count;
                auditStatus=p.Done==p.Count?T("Сравниваю песни…","Порівнюю пісні…"):$"{p.Done} / {p.Count}    ·    {p.Name}";
                auditRefresh?.Invoke(false);
            });
            auditReport=await Task.Run(async()=>{
                var files=await library.ReviewFiles(token);
                var installed=Fonts.SystemFontFamilies.SelectMany(f=>f.FamilyNames.Values.Append(f.Source)).ToHashSet(StringComparer.OrdinalIgnoreCase);
                return await LibraryAudit.Run(files,tracks,store.DirectoryPath,installed,meter,token);
            },token);
            auditTime=DateTime.Now;auditStatus="";
        }
        catch(OperationCanceledException){auditStatus=T("Проверка остановлена","Перевірку зупинено");}
        catch(Exception e){auditStatus=e.Message;}
        finally
        {
            auditStop=null;auditBusy=false;
            if(!closingWindow)auditRefresh?.Invoke(true);
        }
    }
    sealed record FindingRow(AuditGroup Group,string Label)
    {
        public override string ToString()=>Label;
    }
    void MaintenanceSettings(StackPanel form)
    {
        var labels=new (Finding Flag,string Title)[]{
            (Finding.None,T("Все результаты","Усі результати")),
            (Finding.Exact,T("Точные копии","Точні копії")),
            (Finding.Aliases,T("Разные названия","Різні назви")),
            (Finding.SameText,T("Одинаковый текст","Однаковий текст")),
            (Finding.DifferentLayout,T("Разное оформление","Різне оформлення")),
            (Finding.Versions,T("Возможные версии","Можливі версії")),
            (Finding.Damaged,T("Ошибка чтения","Помилка читання")),
            (Finding.EmptySlides,T("Пустые слайды","Порожні слайди")),
            (Finding.Fonts,T("Нет шрифта","Немає шрифту")),
            (Finding.LostTrack,T("Нет сопровождения","Немає супроводу")),
            (Finding.Missing,T("Файл не найден","Файл не знайдено")),
            (Finding.Unavailable,T("Нет доступа","Немає доступу"))};
        string Tags(Finding value)=>string.Join(" · ",labels.Skip(1).Where(t=>(value&t.Flag)!=0).Select(t=>t.Title));
        var head=new WrapPanel();
        var scan=Button(T("Проверить библиотеку","Перевірити бібліотеку"),()=>{if(!auditBusy)auditTask=CheckLibrary();});
        scan.Style=(Style)FindResource("AccentButton");scan.Tag="StartLibraryAudit";head.Children.Add(scan);
        var cancel=Button(T("Остановить","Зупинити"),()=>auditStop?.Cancel());cancel.Tag="StopLibraryAudit";head.Children.Add(cancel);
        head.Children.Add(Button(T("Папки…","Папки…"),()=>SelectSettingsCategory("folders")));
        head.Children.Add(Button(T("Корзина","Кошик"),Trash));form.Children.Add(head);
        var meter=new ProgressBar{Minimum=0,Maximum=1,Height=4,Margin=new Thickness(3,7,3,5),Foreground=accent};
        form.Children.Add(meter);
        var statusLine=Text("",true);statusLine.Tag="AuditStatus";form.Children.Add(statusLine);
        var report=new StackPanel();form.Children.Add(report);
        var summary=Text("");summary.Tag="AuditSummary";report.Children.Add(summary);
        var category=new ComboBox{Tag="AuditFilter",Margin=new Thickness(3),MinWidth=195};
        var search=new TextBox{Tag="AuditQuery",Margin=new Thickness(3),ToolTip=T("Поиск по имени или папке","Пошук за назвою або папкою")};
        var filters=new DockPanel();DockPanel.SetDock(category,Dock.Left);filters.Children.Add(category);
        var lens=Text(T("Найти","Знайти"),true);DockPanel.SetDock(lens,Dock.Left);filters.Children.Add(lens);
        filters.Children.Add(search);report.Children.Add(filters);
        var list=new ListBox{Height=148,Tag="AuditResults",Margin=new Thickness(3)};
        ScrollViewer.SetHorizontalScrollBarVisibility(list,ScrollBarVisibility.Disabled);
        VirtualizingPanel.SetVirtualizationMode(list,VirtualizationMode.Recycling);
        report.Children.Add(list);
        var detail=new StackPanel();report.Children.Add(detail);
        bool updating=false;
        var views=new Dictionary<Finding,AuditGroup[]>();
        void Select(AuditGroup group)
        {
            detail.Children.Clear();
            var files=group.Files;
            var flags=Text(Tags(group.Flags));flags.Foreground=accent;flags.FontWeight=FontWeights.SemiBold;detail.Children.Add(flags);
            var picker=new ComboBox{Tag="AuditVersions",Margin=new Thickness(3),ItemsSource=files,SelectedIndex=0};
            detail.Children.Add(picker);
            var item=new StackPanel();detail.Children.Add(item);
            void Draw()
            {
                item.Children.Clear();
                if(picker.SelectedItem is not Inspection file)return;
                var path=Text(file.Path,true);path.ToolTip=file.Path;item.Children.Add(path);
                if(file.Deck is {} deck)
                {
                    string sizes=file.Bytes>=1048576?$"{file.Bytes/1048576d:0.0} МБ":$"{Math.Max(1,file.Bytes/1024)} КБ";
                    item.Children.Add(Text(T("Слайдов · ","Слайдів · ")+deck.Slides.Length+"    ·    "+sizes+"    ·    "+file.Modified.ToString("dd.MM.yyyy  HH:mm")+
                        (file.Preferred?T("    ★  Основная версия","    ★  Основна версія"):""),true));
                    if(deck.Empty.Length>0)item.Children.Add(Text(T("Пустые слайды · ","Порожні слайди · ")+string.Join(", ",deck.Empty)));
                    if(file.AbsentFonts.Length>0)item.Children.Add(Text(T("Не установлены · ","Не встановлено · ")+string.Join(", ",file.AbsentFonts)));
                }
                if(file.Error!="")item.Children.Add(Text(file.Error));
                foreach(var binding in file.Lost)
                {
                    var source=binding.Queue==null?T("Текущая очередь","Поточна черга"):binding.Name;
                    item.Children.Add(Text(source+"   ·   "+binding.Track));
                    item.Children.Add(Button(T("Выбрать сопровождение…","Вибрати супровід…"),()=>{
                        var dialog=new OpenFileDialog{Filter=MusicFilter};
                        if(dialog.ShowDialog(this)==true&&RepairTrack(binding,dialog.FileName))auditTask=CheckLibrary();
                    }));
                }
                var actions=new WrapPanel();item.Children.Add(actions);
                if(files.Length>1)
                {
                    var compare=Button(T("Сравнить…","Порівняти…"),()=>ReviewComparison(files,file));
                    compare.Tag="CompareCopies";actions.Children.Add(compare);
                    if(file.Deck!=null&&!file.Preferred)
                    {
                        var primary=Button(T("Сделать основной","Зробити основною"),()=>_=Commit(file,false));
                        primary.Tag="SetPrimaryCopy";actions.Children.Add(primary);
                    }
                }
                if(file.Registered&&!file.Preferred&&!file.Flags.HasFlag(Finding.Unavailable))
                {
                    var trash=Button(T("В корзину…","До кошика…"),()=>{
                        var message=file.Path+"\n\n"+T("Запись исчезнет из библиотеки. Оригинал на диске, музыка и сохранённые очереди останутся на месте.",
                            "Запис зникне з бібліотеки. Оригінал на диску, музика та збережені черги залишаться на місці.");
                        if(AppDialogs.Confirm(this,T("Переместить запись в корзину?","Перемістити запис до кошика?"),message,()=>{},state.Language=="uk"))
                            _=Commit(file,true);
                    });
                    trash.Tag="TrashReviewedCopy";actions.Children.Add(trash);
                }
                if(file.Deck!=null)actions.Children.Add(Button(T("В докладчик","До доповідача"),()=>OpenPresenter(file.Path)));
            }
            picker.SelectionChanged+=(_,_)=>Draw();Draw();
        }
        void Filter(Inspection? focus=null)
        {
            if(updating||auditReport==null||category.SelectedIndex<0)return;
            var flag=labels[category.SelectedIndex].Flag;
            var query=search.Text.Trim();
            string Label(AuditGroup group)
            {
                var title=group.Files[0].Name;
                string tag=labels.Skip(1).First(t=>(t.Flag&group.Flags)!=0).Title;
                if(group.Files.Length>1&&flag==Finding.None)tag=T("Версий · ","Версій · ")+group.Files.Length;
                else if(group.Files.Length>1)tag+=" · "+group.Files.Length;
                return tag+"    —    "+title;
            }
            var rows=views[flag].Where(g=>query==""||g.Files.Any(f=>f.Path.Contains(query,StringComparison.CurrentCultureIgnoreCase)))
                .Select(g=>new FindingRow(g,Label(g))).ToArray();
            list.ItemsSource=rows;
            if(rows.Length>0)
            {
                list.SelectedIndex=Math.Max(0,Array.FindIndex(rows,r=>focus!=null&&r.Group.Files.Contains(focus)));
                list.ScrollIntoView(list.SelectedItem);
            }
            else{detail.Children.Clear();detail.Children.Add(Text(T("По этому фильтру ничего не найдено","За цим фільтром нічого не знайдено"),true));}
        }
        list.SelectionChanged+=(_,_)=>{if(list.SelectedItem is FindingRow row)Select(row.Group);};
        category.SelectionChanged+=(_,_)=>Filter();search.TextChanged+=(_,_)=>Filter();
        void Refresh(bool populate)
        {
            scan.IsEnabled=!auditBusy;report.IsEnabled=!auditBusy;
            cancel.Visibility=meter.Visibility=auditStop!=null?Visibility.Visible:Visibility.Collapsed;
            meter.Value=auditProgress;
            statusLine.Text=auditStatus!=""?auditStatus:T("Проверяются PPT и PPTX в подключённых папках и привязки музыки. В корзину попадут только выбранные вами записи.",
                "Перевіряються PPT і PPTX у підключених папках та прив’язки музики. До кошика потраплять лише вибрані вами записи.");
            report.Visibility=auditReport==null?Visibility.Collapsed:Visibility.Visible;
            if(!populate||auditReport==null)return;
            var groups=auditReport.Groups;
            int copies=groups.Count(g=>g.Files.Length>1);
            summary.Text=T("Проверено ","Перевірено ")+auditReport.Total+T("    ·    Групп совпадений ","    ·    Груп збігів ")+copies+
                T("    ·    С замечаниями ","    ·    Із зауваженнями ")+auditReport.Files.Count(f=>(f.Flags&(Finding.Damaged|Finding.EmptySlides|Finding.Fonts|Finding.LostTrack|Finding.Missing|Finding.Unavailable))!=0)+"    ·    "+auditTime.ToString("HH:mm");
            int previous=Math.Max(0,category.SelectedIndex);updating=true;
            foreach(var label in labels)views[label.Flag]=groups.SelectMany(g=>g.Filter(label.Flag)).ToArray();
            category.ItemsSource=labels.Select(t=>t.Title+"   ·   "+views[t.Flag].Length).ToArray();
            category.SelectedIndex=previous;updating=false;Filter();
        }

        async Task Commit(Inspection file,bool trash)
        {
            if(auditBusy||auditReport==null)return;
            var current=auditReport;
            auditBusy=true;Refresh(false);
            try
            {
                var related=current.Groups.Single(g=>g.Files.Contains(file));
                await Task.Run(()=>library.MarkReviewed(related.Files,file,trash));
                if(trash)current.Files.Remove(file);
                else foreach(var version in related.Files)version.Preferred=version==file;
                await Task.Run(()=>current.Group(default));
                if(closingWindow)return;
                auditStatus=trash?T("В корзине библиотеки · ","У кошику бібліотеки · "):T("Основная версия · ","Основна версія · ");
                auditStatus+=file.Name;AddHistory(auditStatus);RefreshLibrary();
            }
            catch(Exception e){auditStatus=e.Message;}
            finally
            {
                auditBusy=false;if(!closingWindow){auditRefresh?.Invoke(true);if(!trash)Filter(file);}
            }
        }
        auditRefresh=Refresh;Refresh(true);
    }
    bool RepairTrack(BindingInfo lost,string replacement)
    {
        var tracks=lost.Queue==null?state.SongTracks:state.SavedQueues.FirstOrDefault(q=>q.Id==lost.Queue)?.Tracks;
        if(tracks==null||!tracks.TryGetValue(lost.Path,out string? old)||old!=lost.Track||!File.Exists(replacement))
        {
            ShowNotice(NoticeLevel.Warning,T("Повторите проверку библиотеки","Повторіть перевірку бібліотеки"));return false;
        }
        tracks[lost.Path]=replacement;
        if(!TryPersist()){tracks[lost.Path]=old;return false;}
        RefreshQueue();return true;
    }
}
