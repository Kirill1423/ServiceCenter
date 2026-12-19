// SPDX-License-Identifier: GPL-3.0-only
using System.IO;
using System.Net.Sockets;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using ServiceCenter.Comparison;

namespace ServiceCenter;

public sealed partial class MainWindow
{
    ComparisonPane? comparison;
    void OpenComparison()
    {
        if(!ComparisonConnected)
        {
            if(center.Content!=settingsRoot||settingsRoot==null)Settings();
            SelectSettingsCategory(ComputerMode?"computers":"comparison");
            return;
        }
        comparison??=new ComparisonPane(this);
        comparison.Show();
    }
    async Task CloseComparison()
    {
        if(comparison is { } pane){pane.Window.Close();await pane.Stopped;}
        await DisconnectComparison();
    }

    sealed partial class ComparisonPane
    {
        readonly MainWindow owner;
        public readonly Window Window;
        readonly DockPanel root=new(){Margin=new Thickness(20)};
        readonly DockPanel workspace=new();
        readonly ContentControl content=new(){HorizontalContentAlignment=HorizontalAlignment.Stretch,VerticalContentAlignment=VerticalAlignment.Stretch};
        readonly TextBlock note;
        readonly CancellationTokenSource lifetime=new();
        readonly TaskCompletionSource stopped=new(TaskCreationOptions.RunContinuationsAsynchronously);
        readonly Dictionary<string,RepairReceipt> undo=new(StringComparer.OrdinalIgnoreCase);
        public Task Stopped=>stopped.Task;
        Action? endSharing;
        Task? work;
        readonly Button cancel;
        CancellationTokenSource? current;
        string T(string ru,string uk)=>owner.T(ru,uk);
        string Cache=>Path.Combine(owner.store.DirectoryPath,"comparison-cache");
        string Backups=>Path.Combine(owner.store.DirectoryPath,"comparison-backups");
        TextBlock Label(string value,bool subdued=false)=>owner.Text(value,subdued);
        Button ActionButton(string label,Action action,string tag="",bool accent=false)
        {
            var b=owner.Button(label,action);b.Tag=tag;
            if(accent)b.Style=(Style)owner.FindResource("AccentButton");return b;
        }
        static void Docked(DockPanel host,UIElement element,Dock side){DockPanel.SetDock(element,side);host.Children.Add(element);}
        TextBlock Heading(string text)
        {
            var h=Label(text);h.FontWeight=FontWeights.SemiBold;h.FontSize=owner.FontSize+3;return h;
        }
        public ComparisonPane(MainWindow owner)
        {
            this.owner=owner;
            string title=T("Сравнение песен","Порівняння пісень");
            Window=AppDialogs.Create(owner,title,root,1120,746);Window.Tag="CompareSongs";
            Window.MinWidth=Math.Min(820,SystemParameters.WorkArea.Width);
            Window.MinHeight=Math.Min(520,SystemParameters.WorkArea.Height);
            Window.MaxWidth=SystemParameters.WorkArea.Width;Window.MaxHeight=SystemParameters.WorkArea.Height;
            var header=new DockPanel{Margin=new Thickness(0,0,0,10)};
            var role=Label(owner.state.ComparisonPrimary?T("Основной компьютер","Основний комп’ютер"):T("Второй компьютер","Другий комп’ютер"),true);
            role.VerticalAlignment=VerticalAlignment.Center;Docked(header,role,Dock.Right);
            var heading=Heading(title);heading.FontSize=22;header.Children.Add(heading);
            Docked(workspace,header,Dock.Top);workspace.Children.Add(content);
            var footer=new DockPanel{Margin=new Thickness(0,10,0,0)};
            cancel=ActionButton(T("Отменить","Скасувати"),()=>current?.Cancel());cancel.Visibility=Visibility.Collapsed;
            Docked(footer,cancel,Dock.Right);note=Label("",true);note.Tag="CompareStatus";footer.Children.Add(note);
            Docked(root,footer,Dock.Bottom);root.Children.Add(workspace);
            Window.Closed+=async(_,_)=>
            {
                lifetime.Cancel();endSharing?.Invoke();
                if(owner.comparison==this)owner.comparison=null;
                try
                {
                    if(work!=null)await work;
                }
                finally{stopped.TrySetResult();}
            };
            BuildRole();
        }
        public void Show()
        {
            if(!Window.IsVisible)Window.Show();
            if(Window.WindowState==WindowState.Minimized)Window.WindowState=WindowState.Normal;
            Window.Activate();
        }
        void BuildRole()
        {
            note.Text=T("Очереди и музыка остаются на своих компьютерах.","Черги й музика залишаються на своїх комп’ютерах.");
            if(owner.state.ComparisonPrimary)BuildPrimary();else BuildSecondary();
        }
        void Run(Func<CancellationToken,Task> action)
        {
            if(current!=null||lifetime.IsCancellationRequested)return;
            work=Execute(action);
        }
        async Task Execute(Func<CancellationToken,Task> action)
        {
            using var operation=CancellationTokenSource.CreateLinkedTokenSource(lifetime.Token);
            current=operation;workspace.IsEnabled=false;cancel.Visibility=Visibility.Visible;
            try{await action(operation.Token);}
            catch(OperationCanceledException){note.Text=operation.IsCancellationRequested?T("Операция отменена","Операцію скасовано"):T("Время ожидания истекло. Проверьте подключение.","Час очікування минув. Перевірте підключення.");}
            catch(Exception error)when(error is SocketException or EndOfStreamException or System.Security.Authentication.AuthenticationException)
            {
                note.Text=T("Проверьте код, адрес и порт. Убедитесь, что доступ открыт на основном ПК и оба компьютера в одной сети.",
                    "Перевірте код, адресу й порт. Переконайтеся, що доступ відкрито на основному ПК й обидва комп’ютери в одній мережі.");
            }
            catch(Exception error){note.Text=T("Не удалось завершить операцию. ","Не вдалося завершити операцію. ")+error.Message;}
            finally{cancel.Visibility=Visibility.Collapsed;workspace.IsEnabled=true;current=null;}
        }
        void BuildPrimary()
        {
            var page=new DockPanel();content.Content=page;
            var connection=new StackPanel();
            connection.Children.Add(Label(T("Отметьте песни для второго компьютера. Пока идёт сравнение, оставьте окно открытым.",
                "Позначте пісні для другого комп’ютера. Поки триває порівняння, залиште вікно відкритим."),true));
            var list=new ListBox{HorizontalContentAlignment=HorizontalAlignment.Stretch,Tag="ComparisonChoices"};
            var choices=new List<(string Path,CheckBox Box,TextBlock Result)>();
            var all=new WrapPanel();
            void Reload()
            {
                choices.Clear();list.Items.Clear();
                foreach(string path in owner.state.SongQueue.Distinct(StringComparer.OrdinalIgnoreCase))
                {
                    var row=new DockPanel{Margin=new Thickness(7,6,7,6)};
                    var box=new CheckBox{Content=Path.GetFileName(path),Foreground=owner.fg,IsChecked=true,ToolTip=path};
                    var result=Label("",true);result.Margin=new Thickness(6,0,2,0);
                    Docked(row,result,Dock.Right);row.Children.Add(box);list.Items.Add(row);choices.Add((path,box,result));
                }
                if(choices.Count==0)list.Items.Add(Label(T("Добавьте песни в очередь и нажмите «Обновить».","Додайте пісні до черги й натисніть «Оновити».")));
            }
            var start=ActionButton(T("Передать выбранные","Передати вибрані"),()=>{},"ShareComparison",true);
            start.Click+=(_,_)=>
            {
                if(endSharing!=null)
                {
                    endSharing();
                    note.Text=T("Передача остановлена. Можно выбрать другие песни.","Передачу зупинено. Можна вибрати інші пісні.");
                    return;
                }
                var session=owner.comparisonHost;
                if(session==null)return;
                var picked=choices.Where(c=>c.Box.IsChecked==true).ToArray();
                if(picked.Length is 0 or >SongComparison.MaxSongs){note.Text=T("Отметьте от 1 до 500 песен.","Позначте від 1 до 500 пісень.");return;}
                foreach(var choice in choices){choice.Result.Text="";choice.Result.ToolTip=null;choice.Box.IsEnabled=false;}
                all.IsEnabled=false;
                start.Content=T("Завершить сравнение","Завершити порівняння");
                note.Text=T("На втором компьютере нажмите «Сравнить».","На другому комп’ютері натисніть «Порівняти».");
                bool active=true;
                void Requested()=>Window.Dispatcher.InvokeAsync(()=>
                {
                    if(active)note.Text=T("Второй компьютер запросил тексты.","Другий комп’ютер запросив тексти.");
                });
                void Report(int[] counts,int[][]? positions)=>Window.Dispatcher.InvokeAsync(()=>
                {
                    if(!active||counts.Length!=picked.Length)return;
                    owner.RecordComparisons(picked.Select(c=>c.Path).ToArray(),counts);
                    for(int i=0;i<counts.Length;i++)
                    {
                        var label=picked[i].Result;
                        label.Text=ResultLabel(counts[i]);label.ToolTip=null;
                        label.Foreground=counts[i]==0?owner.accent:counts[i]>0?Brushes.SandyBrown:owner.muted;
                        if(counts[i]<=0||positions==null)continue;
                        static string Number(int n,int end)=>n==0?"—":end>n?n+"–"+end:n.ToString();
                        int width=positions[i].Length==4*Math.Min(100,counts[i])?4:2;
                        var numbers=positions[i].Chunk(width).Select(p=>Number(p[0],p.ElementAtOrDefault(2))+" ↔ "+Number(p[1],p.ElementAtOrDefault(3))).ToArray();
                        label.Text+="    "+string.Join("    ",numbers.Take(3))+(numbers.Length>3?"  …":"");
                        label.ToolTip=T("Слайды основного и второго ПК","Слайди основного й другого ПК")+"\n"+
                            string.Join("\n",numbers.Chunk(4).Select(line=>string.Join("    ",line)))+(counts[i]>100?"\n…":"");
                    }
                    note.Text=Summary(counts);
                });
                endSharing=()=>
                {
                    active=false;
                    session.SelectSongs([]);
                    session.Requested-=Requested;session.Report-=Report;
                    endSharing=null;
                    foreach(var choice in choices)choice.Box.IsEnabled=true;
                    all.IsEnabled=true;start.Content=T("Передать выбранные","Передати вибрані");
                };
                session.Requested+=Requested;session.Report+=Report;
                session.SelectSongs(picked.Select(c=>c.Path).ToArray());
            };
            var actions=new DockPanel{Margin=new Thickness(0,2,0,10)};
            Docked(actions,start,Dock.Right);actions.Children.Add(all);
            all.Children.Add(ActionButton(T("Вся очередь","Уся черга"),()=>choices.ForEach(c=>c.Box.IsChecked=true)));
            all.Children.Add(ActionButton(T("Снять отметки","Зняти позначки"),()=>choices.ForEach(c=>c.Box.IsChecked=false)));
            all.Children.Add(ActionButton(T("Обновить","Оновити"),Reload));
            connection.Children.Add(actions);Docked(page,connection,Dock.Top);page.Children.Add(list);
            Reload();
        }
        string ResultLabel(int count)=>count switch
        {
            -2=>T("Не проверено","Не перевірено"),-1=>T("Нужна проверка","Потрібна перевірка"),
            0=>T("Совпадает","Збігається"),_=>T("Различий — ","Відмінностей — ")+count
        };
        string Summary(int[] values)=>T("Совпадают — ","Збігаються — ")+values.Count(c=>c==0)+T("   ·   С различиями — ","   ·   З відмінностями — ")+values.Count(c=>c>0)+T("   ·   Не проверены — ","   ·   Не перевірено — ")+values.Count(c=>c<0);
    }
}
