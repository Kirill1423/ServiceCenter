// SPDX-License-Identifier: GPL-3.0-only
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using ServiceCenter.Telegram;

namespace ServiceCenter;

public sealed partial class MainWindow
{
    FileChoice? ChoosePresentation(string remote,List<LocalVersion> variants,bool present,CancellationToken token)
    {
        var root=new DockPanel{Margin=new Thickness(20)};
        var header=new StackPanel();DockPanel.SetDock(header,Dock.Top);root.Children.Add(header);
        var title=Text(T("Эта песня уже есть на компьютере","Ця пісня вже є на комп’ютері"));
        title.FontSize=22;title.FontWeight=FontWeights.SemiBold;header.Children.Add(title);
        var selector=new ComboBox{ItemsSource=variants,SelectedIndex=0,Margin=new Thickness(3,12,3,9),Tag="LocalSongVersions"};
        if(variants.Count>1)header.Children.Add(selector);
        var summary=Text("",true);summary.Tag="ComparisonStatus";header.Children.Add(summary);
        var footer=new StackPanel();DockPanel.SetDock(footer,Dock.Bottom);root.Children.Add(footer);
        var save=new CheckBox{Content=T("Сохранить копию из Telegram в библиотеку","Зберегти копію з Telegram до бібліотеки"),Foreground=fg,Margin=new Thickness(5,12,0,4),Tag="SaveTelegramCopy"};
        footer.Children.Add(save);
        var actions=new WrapPanel{HorizontalAlignment=HorizontalAlignment.Right,Margin=new Thickness(0,6,0,0)};
        footer.Children.Add(actions);
        var lines=new StackPanel();
        var scroll=new ScrollViewer{Content=lines,VerticalScrollBarVisibility=ScrollBarVisibility.Auto,HorizontalScrollBarVisibility=ScrollBarVisibility.Disabled};
        root.Children.Add(scroll);
        var frame=new Border{Background=bg,Child=root};
        var window=TelegramDialog(T("Сравнение версий песни","Порівняння версій пісні"),frame,940,536);
        window.Tag="PresentationChoice";window.MaxHeight=SystemParameters.WorkArea.Height;window.MaxWidth=SystemParameters.WorkArea.Width;
        FileChoice? result=null;
        var queued=variants.FirstOrDefault(v=>v.Queued);
        var cancel=Button(T("Отмена","Скасувати"),()=>window.Close());cancel.IsCancel=true;
        void Accept(string path){result=new(path,save.IsChecked==true,queued?.Path);window.DialogResult=true;}
        var local=Button("",()=>Accept(((LocalVersion)selector.SelectedItem).Path));local.Tag="ChooseLocalPresentation";
        var tg=Button("",()=>Accept(remote));tg.Tag="ChooseTelegramPresentation";
        actions.Children.Add(cancel);actions.Children.Add(local);actions.Children.Add(tg);
        CancellationTokenSource? comparing=null;
        string FileInfoLabel(string path)=>Path.GetFileName(path)+"  ·  "+new FileInfo(path).Length/1024+" КБ";
        Grid Pair(string l,string r,bool heading=false,bool change=false)
        {
            var grid=new Grid();
            for(int i=0;i<2;i++)
            {
                grid.ColumnDefinitions.Add(new ColumnDefinition());
                var text=Text(i==0?l:r);text.Margin=new Thickness(12,9,12,9);
                if(heading){text.Foreground=accent;text.FontWeight=FontWeights.SemiBold;}
                if(change)
                {
                    var own=(i==0?l:r).Split('\n');
                    var other=(i==0?r:l).Split('\n').Skip(1).Select(s=>s.Trim()).ToHashSet();
                    text.Inlines.Clear();
                    text.Inlines.Add(new System.Windows.Documents.Run(own[0]){Foreground=muted,FontWeight=FontWeights.SemiBold});
                    foreach(var line in own.Skip(1))
                    {
                        bool different=!other.Contains(line.Trim());
                        text.Inlines.Add(new System.Windows.Documents.LineBreak());
                        text.Inlines.Add(new System.Windows.Documents.Run(line){Foreground=different?(i==0?new SolidColorBrush(Color.FromRgb(255,193,115)):accent):fg,
                            FontWeight=different?FontWeights.SemiBold:FontWeights.Normal,FontSize=16});
                    }
                }
                var cell=new Border{Background=surface,CornerRadius=new CornerRadius(6),Margin=new Thickness(3),Child=text};
                Grid.SetColumn(cell,i);grid.Children.Add(cell);
            }
            return grid;
        }
        var headings=new ContentControl{HorizontalContentAlignment=HorizontalAlignment.Stretch,Margin=new Thickness(0,9,0,0)};
        header.Children.Add(headings);
        async void Compare()
        {
            if(selector.SelectedItem is not LocalVersion version)return;
            comparing?.Cancel();
            using var work=CancellationTokenSource.CreateLinkedTokenSource(token);comparing=work;
            lines.Children.Clear();scroll.ScrollToHome();
            local.Content=version.Queued?T("Открыть из очереди","Відкрити з черги"):
                queued!=null?T("Заменить на местную","Замінити на місцеву"):
                present?T("Открыть с компьютера","Відкрити з комп’ютера"):T("В очередь с компьютера","У чергу з комп’ютера");
            tg.Content=queued!=null?T("Заменить версией Telegram","Замінити версією Telegram"):
                present?T("Открыть из Telegram","Відкрити з Telegram"):T("В очередь из Telegram","У чергу з Telegram");
            if(version.Queued&&!present)local.Content=T("Оставить в очереди","Залишити в черзі");
            title.Text=queued!=null?T("Эта песня уже в очереди","Ця пісня вже в черзі"):
                T("Эта песня уже есть на компьютере","Ця пісня вже є на комп’ютері");
            selector.ToolTip=version.Path;
            summary.Text=T("Сравниваю файлы и текст слайдов…","Порівнюю файли й текст слайдів…");
            try
            {
                headings.Content=Pair((version.Queued?T("Очередь","Черга"):T("Компьютер","Комп’ютер"))+"  ·  "+FileInfoLabel(version.Path),"Telegram  ·  "+FileInfoLabel(remote),true);
                string cache=Path.Combine(store.DirectoryPath,"comparison-cache");
                var comparison=await Task.Run(()=>PresentationComparison.Compare(version.Path,remote,cache,work.Token),work.Token);
                if(work.IsCancellationRequested)return;
                if(comparison.Identical)
                    summary.Text=T("Файлы полностью совпадают.","Файли повністю збігаються.");
                else if(!comparison.TextAvailable)
                    summary.Text=T("Файлы отличаются. Для PDF и слайдов без текстового слоя сравнение слов недоступно.","Файли відрізняються. Для PDF і слайдів без текстового шару порівняння слів недоступне.");
                else
                {
                    summary.Text=T("Слайдов","Слайдів")+$"  {comparison.LocalCount} / {comparison.RemoteCount}    ·    "+
                        (comparison.Changes.Count==0?T("Текст совпадает. Оформление может отличаться.","Текст збігається. Оформлення може відрізнятися."):
                        T("Различий","Відмінностей")+"  "+comparison.Changes.Count);
                    string Caption(int? n,string text)=>n==null?T("Слайда нет","Слайда немає"):
                        T("Слайд ","Слайд ")+n+"\n"+(text==""?T("Без текста","Без тексту"):text);
                    foreach(var change in comparison.Changes.Take(120))
                        lines.Children.Add(Pair(Caption(change.LocalNumber,change.Local),Caption(change.RemoteNumber,change.Remote),change:true));
                    if(comparison.Changes.Count>120)lines.Children.Add(Text(T("Показаны первые 120 различий.","Показано перші 120 відмінностей."),true));
                }
                if(lines.Children.Count==0)
                {
                    lines.Children.Add(Pair(Path.GetFileName(Path.GetDirectoryName(version.Path))??"",T("Отдельная копия из Telegram","Окрема копія з Telegram")));
                    lines.Children.Add(Text(T("Выберите, какую версию использовать. Исходные файлы останутся без изменений.","Виберіть версію. Початкові файли залишаться без змін."),true));
                }
            }
            catch(OperationCanceledException){}
            catch(Exception error){if(!work.IsCancellationRequested)summary.Text=T("Не удалось сравнить слайды. ","Не вдалося порівняти слайди. ")+error.Message;}
            finally{if(comparing==work)comparing=null;}
        }
        selector.SelectionChanged+=(_,_)=>Compare();
        window.Loaded+=(_,_)=>Compare();
        window.Closed+=(_,_)=>comparing?.Cancel();
        using var registration=token.Register(()=>Dispatcher.BeginInvoke(()=>{if(window.IsVisible)window.Close();}));
        window.ShowDialog();
        return result;
    }
}
