// SPDX-License-Identifier: GPL-3.0-only
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

namespace ServiceCenter;

public sealed partial class MainWindow
{
    Border StepCard(ServicePlan plan,ServiceStep step,int index,bool selected)
    {
        bool active=step.Id==plan.Current;
        var stack=new StackPanel();
        var card=new Border{Child=stack,Background=active?new SolidColorBrush(Color.FromRgb(19,52,59)):selected?(Brush)FindResource("AppInput"):Brushes.Transparent,
            BorderBrush=active?accent:(Brush)FindResource("AppBorder"),CornerRadius=new CornerRadius(7),
            BorderThickness=active||selected?new Thickness(1):new Thickness(0,0,0,1),
            Margin=new Thickness(1,1,3,2),Padding=new Thickness(3),AllowDrop=true,Tag=step.Id};
        PlanDropZone(card,plan,step);
        var head=new DockPanel();
        var check=new CheckBox{IsChecked=step.Done,VerticalAlignment=VerticalAlignment.Center,Margin=new Thickness(4,0,2,0),
            ToolTip=T("Пункт выполнен","Пункт виконано"),Tag="StepDone"};
        check.Click+=(_,_)=>{step.Done=check.IsChecked==true;RefreshPlan(step);};
        head.Children.Add(check);
        var more=Compact("⋯",T("Изменить пункт и материалы","Змінити пункт і матеріали"),()=>StepDialog(plan,step));
        more.Tag="EditStep";more.Padding=new Thickness(4,2,4,2);more.Style=(Style)FindResource("TitleCommand");
        DockPanel.SetDock(more,Dock.Right);head.Children.Add(more);
        var open=Compact("",T("Открыть в предпросмотре · ","Відкрити в перегляді · ")+step.Title,()=>PreviewStep(plan,step,step.Position));
        open.Style=(Style)FindResource("TitleCommand");open.Tag="PreviewStep";open.Padding=new Thickness(2,5,2,5);
        open.HorizontalContentAlignment=HorizontalAlignment.Stretch;
        var content=new DockPanel();
        var number=Text(active?"▶":(index+1).ToString("00"),true);
        number.Width=17;number.Margin=new Thickness(0,3,5,0);number.FontSize=11;if(active||step.Done)number.Foreground=accent;
        content.Children.Add(number);
        var lines=new StackPanel();
        var title=Text(step.Title,step.Done&&!active);title.FontWeight=active?FontWeights.SemiBold:FontWeights.Normal;
        title.Margin=new Thickness(0);lines.Children.Add(title);
        if(!selected&&(step.Items.Count>0||step.Note!=""))
        {
            string label=step.Items.Count==0?"":MaterialKinds[(int)step.Items[0].Kind];
            if(step.Items.Count>1)label+="  +"+(step.Items.Count-1);
            if(step.Note!="")label+=(label!=""?"  ·  ":"")+T("Заметка","Нотатка");
            var hint=Text(label,true);hint.FontSize=11;hint.Margin=new Thickness(0,2,0,0);lines.Children.Add(hint);
        }
        content.Children.Add(lines);open.Content=content;
        head.Children.Add(open);stack.Children.Add(head);
        DragStep(open,step);
        var menu=new ContextMenu();
        MaterialChoice(menu,T("Изменить пункт…","Змінити пункт…"),()=>StepDialog(plan,step));
        MaterialChoice(menu,T("Вверх","Угору"),()=>MoveStep(plan,step,index-1)).IsEnabled=index>0;
        MaterialChoice(menu,T("Вниз","Униз"),()=>MoveStep(plan,step,index+1)).IsEnabled=index<plan.Steps.Count-1;
        MaterialChoice(menu,T("Убрать пункт…","Прибрати пункт…"),()=>DeleteStep(plan,step));
        card.ContextMenu=menu;
        if(!selected)return card;
        if(step.Note.Length>0)
        {
            var note=Text(step.Note);note.Foreground=new SolidColorBrush(Color.FromRgb(249,207,135));note.FontSize=12;
            note.Margin=new Thickness(7,2,5,7);note.ToolTip=T("Заметка оператора","Нотатка оператора");
            stack.Children.Add(note);
        }
        if(step.Items.Count==0)
        {
            var empty=Text(T("Перетащите сюда материал","Перетягніть сюди матеріал"),true);
            empty.FontSize=12;empty.Margin=new Thickness(7,1,4,4);stack.Children.Add(empty);
        }
        foreach(var item in step.Items)
        {
            var source=Compact("",MaterialKinds[(int)item.Kind]+" · "+(item.Source!=""?item.Source:item.Title),
                ()=>PreviewStep(plan,step,step.Items.IndexOf(item)));
            source.Tag="StepMaterial";source.Style=(Style)FindResource("TitleCommand");
            source.HorizontalContentAlignment=HorizontalAlignment.Stretch;
            var row=new DockPanel();
            bool current=active&&step.Items[step.Position]==item;
            var glyph=Text(MaterialGlyphs[(int)item.Kind],true);
            glyph.FontFamily=new FontFamily("Segoe MDL2 Assets");glyph.Margin=new Thickness(0,3,6,0);
            glyph.FontSize=13;row.Children.Add(glyph);
            var name=Text(item.Title,true);name.Margin=new Thickness(0);name.FontSize=12;
            if(current){glyph.Foreground=accent;name.Foreground=accent;source.Background=bg;}
            row.Children.Add(name);source.Content=row;stack.Children.Add(source);
        }
        return card;
    }

    void MoveStep(ServicePlan plan,ServiceStep step,int index)
    {
        ServicePlans.Move(plan.Steps,step,index);RefreshPlan(step);
    }
    void AdvancePlan(ServicePlan plan,int delta)
    {
        if(ServicePlans.Adjacent(plan,delta) is {} step)PreviewStep(plan,step,0);
    }
    void PreviewStep(ServicePlan plan,ServiceStep step,int index)
    {
        if(plan!=ServicePlans.Active(state)||!plan.Steps.Contains(step))return;
        var item=step.Items.ElementAtOrDefault(index);
        if(item!=null)
        {
            if(videoScreen!=null||video is {Playing:true})
            {
                ShowNotice(NoticeLevel.Warning,T("Сначала остановите текущее видео","Спочатку зупиніть поточне відео"));return;
            }
            if(item.Kind<MaterialKind.YouTube&&!File.Exists(item.Source))
            {
                ShowNotice(NoticeLevel.Warning,T("Файл недоступен","Файл недоступний"),item.Source,
                    actionLabel:T("Изменить","Змінити"),action:()=>StepDialog(plan,step));return;
            }
        }
        presenterOpenCancel?.Cancel();CloseSearch();
        plan.Current=step.Id;step.Position=item==null?0:index;
        RefreshPlan(step);
        if(item!=null)PreviewPlanMaterial(item,true);
        else status.Text=T("Пункт без материала · ","Пункт без матеріалу · ")+step.Title;
    }
    void DragStep(Button source,ServiceStep step)
    {
        Point start=default;
        source.PreviewMouseLeftButtonDown+=(_,e)=>start=e.GetPosition(this);
        source.PreviewMouseMove+=(_,e)=>{
            if(!source.IsPressed||e.LeftButton!=MouseButtonState.Pressed)return;
            var delta=e.GetPosition(this)-start;
            if(Math.Abs(delta.X)<SystemParameters.MinimumHorizontalDragDistance&&Math.Abs(delta.Y)<SystemParameters.MinimumVerticalDragDistance)return;
            source.ReleaseMouseCapture();
            DragDrop.DoDragDrop(source,new DataObject("ServiceCenterStep",step),DragDropEffects.Move);
            e.Handled=true;
        };
    }
    void PlanDropZone(UIElement zone,ServicePlan? plan,ServiceStep? target)
    {
        var border=zone as Border;
        var original=border?.BorderBrush;
        void Restore(){if(border!=null)border.BorderBrush=original;}
        zone.DragLeave+=(_,_)=>Restore();
        zone.DragOver+=(_,e)=>{
            e.Handled=true;
            e.Effects=e.Data.GetDataPresent("ServiceCenterStep")?DragDropEffects.Move:
                e.Data.GetDataPresent("ServiceCenterMaterial")||e.Data.GetDataPresent("ServiceCenterSong")||e.Data.GetDataPresent(DataFormats.FileDrop)
                    ?DragDropEffects.Copy:DragDropEffects.None;
            if(e.Effects==DragDropEffects.None)return;
            if(border!=null)border.BorderBrush=accent;
            if(planScroll is {IsVisible:true} scroll)
            {
                double y=e.GetPosition(scroll).Y;
                if(y<24)scroll.LineUp();else if(y>scroll.ActualHeight-24)scroll.LineDown();
            }
        };
        zone.Drop+=(_,e)=>{
            e.Handled=true;Restore();
            if(e.Data.GetData("ServiceCenterStep") is ServiceStep from&&plan!=null&&plan.Steps.Contains(from))
                MoveStep(plan,from,target==null?plan.Steps.Count-1:plan.Steps.IndexOf(target));
            else if(e.Data.GetData("ServiceCenterMaterial") is MaterialRow row)AddToPlan([row.Item],target);
            else if(e.Data.GetData("ServiceCenterSong") is string path)AddPlanPaths([path],target);
            else if(e.Data.GetData(DataFormats.FileDrop) is string[] files)AddPlanPaths(files,target);
        };
    }
}
