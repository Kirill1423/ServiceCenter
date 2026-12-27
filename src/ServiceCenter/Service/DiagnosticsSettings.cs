// SPDX-License-Identifier: GPL-3.0-only

using System.Windows;
using System.Windows.Controls;
using Microsoft.Win32;

namespace ServiceCenter;

public sealed partial class MainWindow
{
    void DiagnosticsSettings(StackPanel form)
    {
        DiagnosticSnapshot? snapshot=null;
        CancellationTokenSource? pending=null;
        var summary=Text(T("Проверьте подключение, устройства и файлы текущего сценария или очереди. Показ и воспроизведение не изменятся.",
            "Перевірте підключення, пристрої та файли поточного сценарію або черги. Показ і відтворення не зміняться."),true);
        summary.Tag="DiagnosticSummary";
        var rows=new StackPanel{Tag="DiagnosticRows"};
        var run=Button(T("Проверить систему","Перевірити систему"),()=>{});
        run.Tag="DiagnosticRun";run.Style=(Style)FindResource("AccentButton");
        var save=Button(T("Сохранить отчёт…","Зберегти звіт…"),()=>{
            if(snapshot==null)return;
            var dialog=new SaveFileDialog{Filter=T("Текстовый отчёт","Текстовий звіт")+" (*.txt)|*.txt",DefaultExt=".txt",
                FileName="ServiceCenter-"+snapshot.Time.ToString("yyyy-MM-dd-HHmmss")+".txt"};
            if(dialog.ShowDialog(this)!=true)return;
            try
            {
                snapshot.SaveTo(dialog.FileName);
                summary.Text=T("Отчёт сохранён","Звіт збережено")+" · "+snapshot.Time.ToString("HH:mm:ss");
            }
            catch(Exception){summary.Text=T("Не удалось сохранить. Выберите другую папку.","Не вдалося зберегти. Виберіть іншу папку.");}
        });
        save.Tag="DiagnosticSave";save.IsEnabled=false;
        var bar=new ProgressBar{IsIndeterminate=true,Height=3,Visibility=Visibility.Collapsed,Margin=new Thickness(3,5,3,8)};
        form.Children.Add(new WrapPanel{Children={run,save}});
        form.Children.Add(summary);form.Children.Add(bar);form.Children.Add(rows);
        form.Children.Add(Text(T("Отчёт TXT содержит статусы и показатели на момент проверки. Имена файлов, шрифтов и устройств, адреса, токены и содержимое сообщений не включаются. Доставку сообщений и качество изображения проверьте вручную.",
            "Звіт TXT містить стани й показники на момент перевірки. Назви файлів, шрифтів і пристроїв, адреси, токени та вміст повідомлень не додаються. Доставку повідомлень і якість зображення перевірте вручну."),true));
        AddLoadPanel(form,computerPair is {Saved:true}?computerPair:null);
        form.Unloaded+=(_,_)=>pending?.Cancel();
        run.Click+=async (_,_)=>{
            if(pending!=null){pending.Cancel();return;}
            using var work=pending=new CancellationTokenSource();
            bar.Visibility=Visibility.Visible;run.Content=T("Отмена","Скасувати");
            save.IsEnabled=false;rows.Children.Clear();snapshot=null;
            summary.Text=T("Проверяю систему…","Перевіряю систему…");
            try
            {
                var result=await Diagnose(work.Token);
                work.Token.ThrowIfCancellationRequested();
                foreach(var row in result.Lines.OrderBy(x=>x.Level switch{ServiceLevel.Error=>0,ServiceLevel.Attention=>1,ServiceLevel.Ready=>2,_=>3}))
                {
                    var grid=new Grid{Margin=new Thickness(3,4,3,4)};
                    grid.ColumnDefinitions.Add(new(){Width=new GridLength(108)});
                    grid.ColumnDefinitions.Add(new(){Width=new GridLength(1,GridUnitType.Star)});
                    grid.ColumnDefinitions.Add(new(){Width=GridLength.Auto});
                    var badge=Text(result.Label(row.Level));badge.Foreground=ServiceColor(row.Level);badge.FontWeight=FontWeights.SemiBold;
                    grid.Children.Add(badge);
                    var message=Text(row.Name+" · "+row.Summary+(row.LocalOnly.Length==0?"":"\n"+row.LocalOnly));
                    Grid.SetColumn(message,1);grid.Children.Add(message);
                    if(row.Section!=""&&row.Level is ServiceLevel.Error or ServiceLevel.Attention)
                    {
                        var link=Button(T("Настроить","Налаштувати"),()=>SelectSettingsCategory(row.Section));
                        link.Tag="DiagnosticFix:"+row.Section;link.VerticalAlignment=VerticalAlignment.Center;
                        Grid.SetColumn(link,2);grid.Children.Add(link);
                    }
                    rows.Children.Add(grid);
                }
                snapshot=result;save.IsEnabled=true;
                summary.Text=result.Time.ToString("HH:mm:ss")+" · "+T("Требуют внимания","Потребують уваги")+" · "+result.Issues;
            }
            catch(OperationCanceledException){summary.Text=T("Проверка отменена","Перевірку скасовано");}
            catch(Exception){summary.Text=T("Проверку завершить не удалось. Повторите попытку.","Не вдалося завершити перевірку. Повторіть спробу.");}
            finally{bar.Visibility=Visibility.Collapsed;pending=null;run.Content=T("Проверить систему","Перевірити систему");}
        };
    }
}
