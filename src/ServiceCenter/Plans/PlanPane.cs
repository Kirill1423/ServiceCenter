// SPDX-License-Identifier: GPL-3.0-only
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

namespace ServiceCenter;

public sealed partial class MainWindow
{
    Button songsTab=null!,planTab=null!;
    Guid? selectedStep;
    ScrollViewer? planScroll;
    ServiceStep? SelectedStep(ServicePlan plan)=>plan.Steps.Find(s=>s.Id==selectedStep)??ServicePlans.Current(plan);
    void OpenPanelSelection()
    {
        var list=ActiveList();
        if(!state.PlanMode||list!=queueList){OpenSelected(list);return;}
        if(ServicePlans.Active(state) is {} plan&&SelectedStep(plan) is {} step)PreviewStep(plan,step,step.Position);
    }
    void AddPanelSelection()
    {
        var list=ActiveList();
        if(!state.PlanMode||list==searchResults){QueueAdd(list);return;}
        if(list==materialList&&materialList.SelectedItems.Count>0)
            AddToPlan(PickedMaterials().OrderBy(m=>materialList.Items.IndexOf(m)).Select(m=>m.Item));
    }
    void MovePanelSelection(int delta)
    {
        if(!state.PlanMode){MoveQueue(delta);return;}
        if(ServicePlans.Active(state) is {} plan&&SelectedStep(plan) is {} step)
            MoveStep(plan,step,plan.Steps.IndexOf(step)+delta);
    }

    Grid PlanTabs()
    {
        var tabs=new Grid();
        tabs.ColumnDefinitions.Add(new(){Width=new GridLength(1.35,GridUnitType.Star)});
        tabs.ColumnDefinitions.Add(new());
        Button Tab(bool plan)
        {
            var b=Button("",()=>ChoosePlanMode(plan));
            b.Tag=plan?"PlanTab":"SongsTab";b.Margin=new Thickness(1);b.Padding=new Thickness(1);b.FontSize=12;
            Grid.SetColumn(b,plan?1:0);tabs.Children.Add(b);return b;
        }
        songsTab=Tab(false);planTab=Tab(true);
        tabs.SizeChanged+=(_,_)=>UpdatePlanTabs();
        return tabs;
    }
    void UpdatePlanTabs()
    {
        bool narrow=songsTab.ActualWidth<105;
        songsTab.ToolTip=T("Очередь песен","Черга пісень");
        songsTab.Content=narrow?T("Песни","Пісні"):songsTab.ToolTip;
        planTab.Content=planTab.ToolTip=T("Сценарий","Сценарій");
        foreach(var button in new[]{songsTab,planTab})
        {
            button.Style=(Style)FindResource(state.PlanMode==(button==planTab)?"ActiveTitleCommand":"TitleCommand");
            if(button.ActualWidth is >0 and <65)button.Content=button==songsTab?"♫":"☷";
        }
    }
    void ChoosePlanMode(bool plans)
    {
        state.PlanMode=plans;
        if(!plans)planScroll=null;
        if(!Layout.QueueVisible)ToggleWorkspacePanel("queue");
        RefreshQueuePane();UpdatePanelCommands();UpdatePreparation();Persist();
    }
    void RefreshPlan(ServiceStep? select=null,bool persist=true)
    {
        if(select!=null)selectedStep=select.Id;
        if(state.PlanMode)RefreshQueuePane();
        if(persist){UpdatePreparation();Persist();}
    }
    void SelectPlan(ServicePlan plan)
    {
        state.ActivePlan=plan.Id;selectedStep=plan.Current;
        ChoosePlanMode(true);
    }
    UIElement PlanPane()
    {
        var panel=new DockPanel{Margin=new Thickness(5),Tag="ServicePlan"};
        var plan=ServicePlans.Active(state);
        var top=new DockPanel();
        var more=Compact("⋯",T("Действия со сценарием","Дії зі сценарієм"),()=>{});
        more.Tag="PlanMenu";more.Click+=(_,_)=>PlanMenu(more,plan);
        DockPanel.SetDock(more,Dock.Right);top.Children.Add(more);
        if(plan==null)
        {
            var create=Button(T("Создать сценарий","Створити сценарій"),()=>PlanDialog());
            create.Tag="NewPlan";create.Style=(Style)FindResource("AccentButton");top.Children.Add(create);
            panel.Children.Add(WrapPlanEmpty(top));return panel;
        }
        var picker=new ComboBox{ItemsSource=state.Plans.Where(p=>!p.Template).ToList(),SelectedItem=plan,
            ToolTip=plan.Name,Tag="PlanPicker",Margin=new Thickness(1,1,3,1)};
        picker.SelectionChanged+=(_,_)=>{if(picker.SelectedItem is ServicePlan p&&p!=plan)SelectPlan(p);};
        top.Children.Add(picker);DockPanel.SetDock(top,Dock.Top);panel.Children.Add(top);

        var actions=new DockPanel{Margin=new Thickness(0,5,0,5)};
        var add=Compact(T("＋ Пункт","＋ Пункт"),T("Добавить пункт","Додати пункт"),()=>StepDialog(plan));
        add.Tag="NewStep";DockPanel.SetDock(add,Dock.Right);actions.Children.Add(add);
        int done=plan.Steps.Count(s=>s.Done);
        var count=Text(T("Готово  ","Готово  ")+done+" / "+plan.Steps.Count,true);
        count.FontSize=12;count.VerticalAlignment=VerticalAlignment.Center;count.Margin=new Thickness(4,0,0,0);
        actions.Children.Add(count);DockPanel.SetDock(actions,Dock.Top);panel.Children.Add(actions);
        var progress=new Grid{Height=3,Margin=new Thickness(2,0,2,6),Background=(Brush)FindResource("AppBorder")};
        progress.ColumnDefinitions.Add(new(){Width=new GridLength(done,GridUnitType.Star)});
        progress.ColumnDefinitions.Add(new(){Width=new GridLength(Math.Max(1,plan.Steps.Count)-done,GridUnitType.Star)});
        progress.Children.Add(new Border{Background=accent,CornerRadius=new CornerRadius(2)});
        DockPanel.SetDock(progress,Dock.Top);panel.Children.Add(progress);

        var footer=new StackPanel{Margin=new Thickness(0,6,0,0)};
        var nav=new DockPanel();
        var back=Compact("←",T("Предыдущий пункт","Попередній пункт"),()=>AdvancePlan(plan,-1));
        back.IsEnabled=ServicePlans.Adjacent(plan,-1)!=null;back.Tag="PlanBack";nav.Children.Add(back);
        var next=Compact(plan.Current==null?T("Начать","Почати"):T("Далее →","Далі →"),
            T("Открыть следующий пункт в предпросмотре","Відкрити наступний пункт у перегляді"),()=>AdvancePlan(plan,1));
        next.Tag="PlanNext";next.Style=(Style)FindResource("AccentButton");
        next.IsEnabled=ServicePlans.Adjacent(plan,1)!=null;
        nav.Children.Add(next);footer.Children.Add(nav);
        var send=Compact(T("На другой ПК…","На інший ПК…"),T("Передать копию сценария","Передати копію сценарію"),()=>PlanTransferDialog(plan));
        send.FontSize=13;
        send.Tag="SendPlan";send.IsEnabled=plan.Steps.Count>0;send.Margin=new Thickness(2,5,2,1);
        footer.Children.Add(send);DockPanel.SetDock(footer,Dock.Bottom);panel.Children.Add(footer);

        var steps=new StackPanel();
        var scroll=planScroll=new ScrollViewer{VerticalScrollBarVisibility=ScrollBarVisibility.Auto,
            HorizontalScrollBarVisibility=ScrollBarVisibility.Disabled,Content=steps,AllowDrop=true,Background=Brushes.Transparent};
        PlanDropZone(scroll,plan,null);
        var selected=SelectedStep(plan);
        for(int i=0;i<plan.Steps.Count;i++)
        {
            var step=plan.Steps[i];
            var card=StepCard(plan,step,i,selected==step);
            steps.Children.Add(card);
            if(selected==step)card.Loaded+=(_,_)=>card.BringIntoView(new Rect(0,0,1,Math.Min(card.ActualHeight,scroll.ViewportHeight)));
        }
        if(plan.Steps.Count==0)
            steps.Children.Add(Text(T("Перетащите сюда материалы или добавьте пункт. Можно начать с молитвы или приветствия.",
                "Перетягніть сюди матеріали або додайте пункт. Можна почати з молитви чи привітання."),true));
        else
        {
            var drop=Text(T("＋  Перетащите сюда материал","＋  Перетягніть сюди матеріал"),true);
            drop.FontSize=12;drop.TextAlignment=TextAlignment.Center;drop.Margin=new Thickness(2,12,2,12);
            steps.Children.Add(drop);
        }
        panel.Children.Add(scroll);
        return panel;
    }
    UIElement WrapPlanEmpty(UIElement top)
    {
        planScroll=null;
        var view=new StackPanel();
        view.Children.Add(top);
        view.Children.Add(Text(T("Соберите порядок служения из песен, видео, стихов и заметок.",
            "Складіть порядок служіння з пісень, відео, віршів і нотаток."),true));
        view.Children.Add(Text(T("Начать с шаблона","Почати з шаблону")));
        foreach(var example in ServicePlans.Examples(state.Language=="uk").Concat(state.Plans.Where(p=>p.Template)))
            view.Children.Add(Button(example.Name,()=>PlanDialog(example)));
        var scroll=new ScrollViewer{Content=view,AllowDrop=true,VerticalScrollBarVisibility=ScrollBarVisibility.Auto,
            HorizontalScrollBarVisibility=ScrollBarVisibility.Disabled,Background=Brushes.Transparent};
        PlanDropZone(scroll,null,null);return scroll;
    }
}
