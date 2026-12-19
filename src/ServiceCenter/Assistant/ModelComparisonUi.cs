// SPDX-License-Identifier: GPL-3.0-only
using System.Windows;
using System.Windows.Controls;
using ServiceCenter.Assistant;

namespace ServiceCenter;

public sealed partial class MainWindow
{
    CancellationTokenSource? modelJob;
    readonly List<ModelReport> modelReports=[];
    readonly List<string> modelProblems=[];
    internal Func<string,LocalModel> TrialModel {get;set;}=name=>new LocalModel(name);

    async Task<string> CompareModels(TextBlock statusLine,StackPanel report,CancellationToken token)
    {
        var image=ModelTrials.Card();
        var completed=new List<ModelReport>();
        var problems=new List<string>();
        foreach(var name in new[]{LocalModel.Large,LocalModel.Small})
        {
            token.ThrowIfCancellationRequested();
            try
            {
                statusLine.Text=name+" …";
                completed.Add(await ModelTrials.Run(TrialModel(name),image,index=>
                {
                    string label=index<0?T("Приглашение","Запрошення"):index==0?T("Первый запуск","Перший запуск"):
                        $"{index}/{ModelTrials.Jobs.Length}  ·  "+T(ModelTrials.Jobs[index-1].Ru,ModelTrials.Jobs[index-1].Uk);
                    statusLine.Text=name+"  ·  "+label;
                },token));
            }
            catch(Exception ex)when(!token.IsCancellationRequested)
            {
                problems.Add(name+"  ·  "+(ex is OperationCanceledException?T("Истекло время ожидания","Минув час очікування"):ex.Message));
            }
        }
        token.ThrowIfCancellationRequested();
        modelReports.Clear();modelReports.AddRange(completed);
        modelProblems.Clear();modelProblems.AddRange(problems);
        DrawReports(report);
        return "";
    }

    void DrawReports(StackPanel panel)
    {
        panel.Children.Clear();
        if(modelReports.Count>0)
        {
            var best=ModelReport.Recommend(modelReports);
            var title=Text(best==null?T("Пока нет рекомендации. Проверьте ошибки и время ответа.","Поки немає рекомендації. Перевірте помилки й час відповіді."):
                (modelReports.Count==1?T("Подходит по результатам теста","Підходить за результатами тесту"):T("Рекомендуем на этом ПК","Рекомендуємо на цьому ПК"))+"  ·  "+best.Name);
            title.FontWeight=FontWeights.SemiBold;title.Margin=new Thickness(3,8,3,6);
            panel.Children.Add(title);
            foreach(var r in modelReports)
            {
                string Memory(long? value)=>value.HasValue?$"{value/1073741824d:F1} "+T("ГиБ","ГіБ"):"—";
                var details=new StackPanel();
                details.Children.Add(Text(T("Запуск","Запуск")+$"  {r.Start:F1} с    ·    "+
                    T("ОЗУ Ollama","ОЗП Ollama")+"  "+Memory(r.Ram)+"    ·    "+T("Видеопамять","Відеопам’ять")+"  "+Memory(r.Vram),true));
                details.Children.Add(Text(T("Черновик приглашения","Чернетка запрошення")+$"  ·  {r.DraftSeconds:F1} с"));
                details.Children.Add(Text(r.Draft[..Math.Min(r.Draft.Length,450)],true));
                foreach(var row in r.Results)
                {
                    string label=(row.Passed?"✓  ":"×  ")+T(row.Job.Ru,row.Job.Uk)+$"  ·  {row.Seconds:F1} с";
                    var line=Text(label);
                    if(row.Passed)line.SetResourceReference(TextBlock.ForegroundProperty,"AppAccent");
                    details.Children.Add(line);
                    if(!row.Passed)
                    {
                        string issue=row.Error??T("Ожидалось «","Очікували «")+row.Job.Expected+"»   ·   "+
                            T("Получено «","Отримали «")+row.Answer[..Math.Min(180,row.Answer.Length)]+"»";
                        details.Children.Add(Text(issue,true));
                    }
                }
                var seconds=double.IsFinite(r.Median)?$"{r.Median:F1} с":"—";
                panel.Children.Add(new Expander{Margin=new Thickness(3,3,3,5),Content=details,
                    Header=$"{r.Name}   ·   {r.Score}/{ModelTrials.Jobs.Length}   ·   "+T("медиана","медіана")+"  "+seconds});
            }
            panel.Children.Add(Text(T("Раскройте строку для подробностей. Приоритет у точности, ориентир для текстовых заданий — до 20 с. Модель меняется только по кнопке «Применить».",
                "Розгорніть рядок для подробиць. Пріоритет має точність, орієнтир для текстових завдань — до 20 с. Модель змінюється лише кнопкою «Застосувати»."),true));
        }
        foreach(string issue in modelProblems)panel.Children.Add(Text(issue,true));
    }
}
