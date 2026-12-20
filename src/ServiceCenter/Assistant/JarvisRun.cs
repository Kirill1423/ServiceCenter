// SPDX-License-Identifier: GPL-3.0-only
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using ServiceCenter.Assistant;

namespace ServiceCenter;

public sealed partial class MainWindow
{
    enum RunState { Working, Choice, Stopped, Cancelled, Done }
    sealed class JarvisRun(MainWindow owner,IReadOnlyList<JarvisStep> steps)
    {
        readonly long session=owner.journalSession;
        readonly StackPanel card=owner.Bubble("",tag:"JarvisRun",save:false);
        readonly List<TextBlock> rows=[];
        internal int Done;
        internal bool Current=>owner.journalSession==session&&card.Parent is Border b&&owner.chatLog.Children.Contains(b)&&!owner.closingWindow;
        internal void Show(RunState state)
        {
            if(owner.closingWindow||session!=owner.journalSession)return;
            var heading=(TextBlock)card.Children[0];
            if(rows.Count==0)
            {
                heading.FontWeight=FontWeights.SemiBold;
                heading.Margin=new Thickness(0,0,0,6);
                foreach(var step in steps)
                {
                    var row=owner.Text("");
                    row.Margin=new Thickness(0,2,0,2);
                    rows.Add(row);card.Children.Add(row);
                }
            }
            string title=state switch{
                RunState.Working=>owner.T("Выполняю шаг","Виконую крок"),
                RunState.Choice=>owner.T("Нужен выбор","Потрібен вибір"),
                RunState.Cancelled=>owner.T("Отменено","Скасовано"),
                RunState.Stopped=>owner.T("Остановлено","Зупинено"),
                _=>owner.T("Готово","Готово")};
            heading.Text=title+" · "+(state==RunState.Working?Done+1:Done)+" / "+steps.Count;
            heading.Foreground=state is RunState.Done or RunState.Working?owner.accent:owner.fg;
            for(int i=0;i<steps.Count;i++)
            {
                bool active=i==Done&&state is RunState.Working or RunState.Choice;
                bool stopped=i==Done&&state==RunState.Stopped;
                string prefix=i<Done?"✓":active?state==RunState.Choice?"?":"›":stopped?"×":state==RunState.Working?"·":"–";
                rows[i].Foreground=i<Done?owner.accent:active||stopped?owner.fg:owner.muted;
                rows[i].Text=prefix+"  "+owner.StepTitle(steps[i]);
            }
            if(state is RunState.Done or RunState.Cancelled or RunState.Stopped)
                owner.RememberLine(heading.Text+"\n"+string.Join("\n",rows.Select(x=>x.Text)),false,false);
        }
    }

    string StepTitle(JarvisStep step)=>step.Kind switch
    {
        "project"=>T("Отправить слайд на экран","Надіслати слайд на екран"),
        "hide"=>T("Вернуть фон","Повернути фон"),
        "videoOut"=>T("Показать видео","Показати відео"),
        "verseOut"=>T("Вывести стих","Вивести вірш")+" · "+step.Arg,
        "planSong"=>T("В сценарий","До сценарію")+" · "+step.Arg,
        "planIndex"=>T("Пункт сценария","Пункт сценарію")+" "+step.Number,
        "unqueue"=>T("Убрать из очереди","Прибрати з черги")+" "+step.Number,
        "swap"=>T("Поменять местами","Поміняти місцями")+$" {step.Number} ↔ {step.Arg}",
        "move"=>step.Number>0?T("Далее","Далі"):T("Назад","Назад"),
        "adjacent"=>step.Number>0?T("Следующая песня","Наступна пісня"):T("Предыдущая песня","Попередня пісня"),
        "planMove"=>step.Number>0?T("Следующий пункт","Наступний пункт"):T("Предыдущий пункт","Попередній пункт"),
        "musicPlay"=>T("Включить музыку","Увімкнути музику"),
        "musicPause"=>T("Приостановить музыку","Призупинити музику"),
        "musicStop"=>T("Остановить музыку","Зупинити музику"),
        "videoPlay"=>T("Запустить видео","Запустити відео"),
        "videoPause"=>T("Приостановить видео","Призупинити відео"),
        "videoStop"=>T("Остановить видео","Зупинити відео"),
        "contact"=>T("Переписка в Telegram","Листування в Telegram"),
        "help"=>T("Помощь","Допомога"),"memory"=>T("Память","Пам’ять"),
        "cancel"=>T("Отмена ожидания","Скасування очікування"),
        _=>ActionLabel(step).Trim()
    };

    async Task ExecuteJarvis(IReadOnlyList<JarvisStep> plan,CancellationToken token)
    {
        long started=Environment.TickCount64;
        if(plan.Count==1){await ExecuteStep(plan,0,started,token);return;}
        var run=new JarvisRun(this,plan);
        var end=RunState.Stopped;
        try
        {
            for(int i=0;i<plan.Count;i++)
            {
                run.Show(RunState.Working);
                var document=presenterDocument;
                var slide=previewSlide;
                var queue=state.SongQueue.ToArray();
                await Dispatcher.Yield(DispatcherPriority.Background);
                if(!ReferenceEquals(document,presenterDocument)||slide!=previewSlide||!queue.SequenceEqual(state.SongQueue))
                {Bubble(T("Предпросмотр или очередь изменились. Проверьте их перед продолжением.","Перегляд або черга змінилися. Перевірте їх перед продовженням."));return;}
                token.ThrowIfCancellationRequested();
                if(!run.Current)return;
                var kind=plan[i].Kind;
                if(kind=="project"&&i>0&&plan[i-1].Kind is not ("open" or "openIndex" or "adjacent" or "planIndex" or "planMove" or "slide" or "move"))
                {
                    Bubble(T("Предыдущий шаг не подготовил слайд. Проверьте предпросмотр и дайте команду показа отдельно.",
                        "Попередній крок не підготував слайд. Перевірте перегляд і дайте команду показу окремо."));return;
                }
                if(kind is "contact" or "memory" or "cancel")
                {
                    Bubble(T("Дайте эту команду отдельно. Остальные шаги пропущены.",
                        "Дайте цю команду окремо. Інші кроки пропущено."));return;
                }
                if(!await ExecuteStep(plan,i,started,token))
                {
                    if(songChoice!=null&&kind is "find" or "open" or "planSong" or "add")
                    {
                        songChoice=songChoice with{Run=run};
                        end=RunState.Choice;
                    }
                    return;
                }
                run.Done++;
                if(kind=="verse"&&i+1<plan.Count)
                {
                    Bubble(T("Проверьте найденный стих. Остальные действия запросите отдельно.",
                        "Перевірте знайдений вірш. Інші дії запитайте окремо."));return;
                }
            }
            end=RunState.Done;
        }
        catch(OperationCanceledException){end=RunState.Cancelled;throw;}
        finally{run.Show(end);}
    }
}
