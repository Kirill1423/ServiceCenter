// SPDX-License-Identifier: GPL-3.0-only
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using ServiceCenter.Computers;

namespace ServiceCenter;

public sealed partial class MainWindow
{
    readonly LoadReader loadReader=new();
    FrameworkElement? loadPanel;
    bool WatchingLoad=>loadPanel?.IsVisible==true&&!closingWindow;
    long lastFrame;
    Button? linkBadge;

    void AddStatusStrip(DockPanel root)
    {
        var line=new DockPanel();
        DockPanel.SetDock(line,Dock.Bottom);
        root.Children.Add(line);
        linkBadge=Button("",()=>{if(settingsRoot==null||center.Content!=settingsRoot)OpenSettingsCenter();SelectSettingsCategory("computers");loadPanel?.BringIntoView();});
        linkBadge.Tag="LinkBadge";
        linkBadge.Padding=new Thickness(9,1,9,1);
        linkBadge.Margin=new Thickness(4,2,10,2);
        DockPanel.SetDock(linkBadge,Dock.Right);
        line.Children.Add(linkBadge);line.Children.Add(status);
        UpdateLinkBadge();
    }
    void UpdateLinkBadge()
    {
        if(linkBadge==null)return;
        bool saved=computerPair?.Saved==true;
        linkBadge.Visibility=saved?Visibility.Visible:Visibility.Collapsed;
        if(!saved)return;
        var report=peerReport;
        var mic=computerPair!.Primary?peerServices?.Capturing==true:managedSpeech;
        var label=!computerOnline?T("○ ПК · нет связи","○ ПК · немає зв’язку"):
            T("● ПК на связи","● ПК на зв’язку")+
            (computerPair.Model&&(computerModelFailed||report?.ModelFailed==true)?T("   ·   Джарвис ⚠","   ·   Джарвіс ⚠"):"")+
            (mic?T("   ·   Микрофон включён","   ·   Мікрофон увімкнено"):"");
        if(!Equals(linkBadge.Content,label))linkBadge.Content=label;
        linkBadge.Foreground=computerOnline?accent:fg;
        var tip=computerPair.Peer+T(" · Открыть диагностику"," · Відкрити діагностику");
        if(computerOnline)
        {
            string Ready(bool value)=>value?T("готово","готово"):T("не подключено","не підключено");
            tip+="\n"+T("Песни","Пісні")+" · "+Ready(TransferReady&&report?.Materials!=false);
            tip+="\n"+T("Джарвис","Джарвіс")+" · "+(computerPair.Model?
                Ready(!computerModelFailed&&report?.ModelFailed!=true&&(computerPair.Primary?assistantPair!=null:report?.UsingModel==true)):
                T("локальный режим","локальний режим"));
            tip+="\n"+T("Субтитры","Субтитри")+" · "+Ready((computerCaption??speechReceiver?.Buffer.Snapshot())?.State=="connected");
        }
        if(!Equals(linkBadge.ToolTip,tip))linkBadge.ToolTip=tip;
    }

    void AddLoadPanel(StackPanel form,ComputerPair? pair)
    {
        var box=new StackPanel();
        form.Children.Add(box);
        box.Children.Add(new TextBlock{Text=T("Нагрузка компьютеров","Навантаження комп’ютерів"),
            Style=(Style)FindResource("SectionHeading"),Margin=new Thickness(3,12,3,6)});
        var grid=new Grid();
        box.Children.Add(grid);
        int count=pair==null?2:3;
        for(int i=0;i<count;i++)grid.ColumnDefinitions.Add(new ColumnDefinition());
        TextBlock Cell(int row,int column,string value)
        {
            if(row==grid.RowDefinitions.Count)grid.RowDefinitions.Add(new RowDefinition{Height=GridLength.Auto});
            var text=Text(value,column==0);
            text.Margin=new Thickness(3,4,3,4);
            if(column!=0)text.TextAlignment=TextAlignment.Right;
            if(row==0){text.FontWeight=FontWeights.SemiBold;text.Foreground=accent;}
            Grid.SetColumn(text,column);Grid.SetRow(text,row);grid.Children.Add(text);
            return text;
        }
        Cell(0,0,"");Cell(0,1,T("Этот ПК","Цей ПК"));
        if(pair!=null)Cell(0,2,pair.Primary?T("Второй ПК","Другий ПК"):T("Основной ПК","Основний ПК"));
        string[] names={T("Процессор","Процесор"),T("Память","Пам’ять"),T("Видеокарта","Відеокарта"),T("Видеопамять","Відеопам’ять"),"GPU, °C"};
        var cells=new TextBlock[names.Length,count];
        for(int i=0;i<names.Length;i++)
        {
            Cell(i+1,0,names[i]);
            for(int j=1;j<count;j++)
            {
                cells[i,j]=Cell(i+1,j,"—");
                cells[i,j].Tag="Load"+i+"_"+j;
            }
        }
        var detail=Text("",true);detail.Tag="LoadDetail";box.Children.Add(detail);
        var help=Text(T("Память указана в ГБ. Данные GPU доступны для первой карты NVIDIA с поддержкой NVML. Прочерк означает, что данных нет.",
            "Пам’ять вказано в ГБ. Дані GPU доступні для першої карти NVIDIA з підтримкою NVML. Риска означає, що даних немає."),true);
        box.Children.Add(help);
        static string Used(int? value,int? total)=>value==null?"—":$"{value/1024d:0.#} / {total/1024d:0.#}";
        void Draw(int col,MachineLoad? data)
        {
            if(data?.Valid!=true)data=null;
            string[] values={data?.Cpu is int cpu?cpu+" %":"—",Used(data?.Memory,data?.MemoryTotal),
                data?.Gpu is int gpu?gpu+" %":"—",Used(data?.Video,data?.VideoTotal),
                data?.Temperature is int t?t+" °C":"—"};
            for(int i=0;i<values.Length;i++)if(cells[i,col].Text!=values[i])cells[i,col].Text=values[i];
        }
        void Refresh()
        {
            Draw(1,loadReader.Read());
            if(pair==null){detail.Visibility=Visibility.Collapsed;return;}
            long age=Environment.TickCount64-lastFrame;
            var remote=computerOnline&&lastFrame!=0&&age<4000?peerReport?.Load:null;
            Draw(2,remote);
            detail.Text=!computerOnline?T("Нет связи. Проверьте сеть и запуск программы на другом ПК.","Немає зв’язку. Перевірте мережу й запуск програми на іншому ПК."):
                lastFrame==0?T("Ожидаем данные…","Очікуємо дані…"):
                age>=4000?T("Нет свежих данных","Немає свіжих даних"):
                remote?.Valid==true?T("Последний обмен","Останній обмін")+" · "+DateTime.Now.AddMilliseconds(-age).ToString("HH:mm:ss"):
                T("Ожидаем показатели. Проверьте версию другого ПК.","Очікуємо показники. Перевірте версію іншого ПК.");
        }
        var timer=new DispatcherTimer{Interval=TimeSpan.FromSeconds(1)};
        timer.Tick+=(_,_)=>Refresh();
        box.IsVisibleChanged+=(_,_)=>{
            if(box.IsVisible){loadPanel=box;Refresh();timer.Start();}
            else{timer.Stop();if(loadPanel==box)loadPanel=null;}
        };
    }
}
