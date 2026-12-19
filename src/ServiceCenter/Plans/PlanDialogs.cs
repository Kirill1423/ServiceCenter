// SPDX-License-Identifier: GPL-3.0-only
using System.IO;
using System.Windows;
using System.Windows.Controls;
using Microsoft.Win32;

namespace ServiceCenter;
public sealed partial class MainWindow
{
    void AddPlanPaths(IEnumerable<string> paths,ServiceStep? target=null)
    {
        var picked=new List<MaterialItem>();
        int skipped=0;
        foreach(string source in paths)
        {
            if(!File.Exists(source)){skipped++;continue;}
            try{picked.Add(ServicePlans.FileItem(source));}
            catch(NotSupportedException){skipped++;}
        }
        if(picked.Count>0)AddToPlan(picked,target);
        if(skipped>0)ShowNotice(NoticeLevel.Warning,T("Пропущено файлов · ","Пропущено файлів · ")+skipped,
            T("Проверьте доступность и тип файлов.","Перевірте доступність і тип файлів."));
    }
    void AddToPlan(IEnumerable<MaterialItem> items,ServiceStep? target=null)
    {
        var plan=ServicePlans.Active(state)??ServicePlans.Create(state,T("Новое служение","Нове служіння"));
        if(target!=null&&!plan.Steps.Contains(target))return;
        foreach(var source in items)
        {
            if(target==null)selectedStep=ServicePlans.Append(plan,source).Id;
            else{target.Items.Add(ServicePlans.Copy(source));selectedStep=target.Id;}
        }
        CloseSearch();ChoosePlanMode(true);
        status.Text=T("Добавлено в сценарий · ","Додано до сценарію · ")+plan.Name;
    }
    void DeleteStep(ServicePlan plan,ServiceStep step)
    {
        AppDialogs.Confirm(this,T("Убрать пункт?","Прибрати пункт?"),step.Title,()=>{
            int index=plan.Steps.IndexOf(step);
            plan.Steps.Remove(step);
            if(plan.Current==step.Id)plan.Current=plan.Steps.ElementAtOrDefault(index-1)?.Id;
            selectedStep=plan.Current;RefreshPlan();
        },state.Language=="uk");
    }
    void PlanMenu(Button anchor,ServicePlan? plan)
    {
        var menu=new ContextMenu();
        void Add(string label,Action action)=>MaterialChoice(menu,label,action);
        Add(T("Новый сценарий…","Новий сценарій…"),()=>PlanDialog());
        if(plan!=null)
        {
            Add(T("Переименовать…","Перейменувати…"),()=>PlanDialog(plan,rename:true));
            Add(T("Создать копию…","Створити копію…"),()=>PlanDialog(plan));
            Add(T("Сохранить как шаблон…","Зберегти як шаблон…"),()=>PlanDialog(plan,template:true));
            Add(T("Начать заново…","Почати спочатку…"),()=>AppDialogs.Confirm(this,
                T("Сбросить отметки и текущий пункт?","Скинути позначки та поточний пункт?"),plan.Name,()=>{
                    ServicePlans.Reset(plan);selectedStep=null;RefreshPlan();
                },state.Language=="uk"));
            menu.Items.Add(new Separator());
            if(state.SongQueue.Count>0)Add(T("Добавить очередь песен","Додати чергу пісень"),()=>AddPlanPaths(state.SongQueue));
            if(materialList.SelectedItems.Count>0)Add(T("Добавить выбранные материалы","Додати вибрані матеріали"),
                ()=>AddToPlan(PickedMaterials().OrderBy(m=>materialList.Items.IndexOf(m)).Select(m=>m.Item)));
            Add(T("Добавить файлы…","Додати файли…"),()=>{if(PickPlanFiles(this) is {Length:>0} files)AddToPlan(files);});
        }
        if(state.Plans.Any(p=>p.Template))
        {
            var manage=new MenuItem{Header=T("Удалить шаблон","Видалити шаблон")};
            foreach(var t in state.Plans.Where(p=>p.Template))MaterialChoice(manage,t.Name,()=>DeletePlan(t));
            menu.Items.Add(manage);
        }
        if(plan!=null)Add(T("Удалить сценарий…","Видалити сценарій…"),()=>DeletePlan(plan));
        PopupMenu(anchor,menu);
    }
    void DeletePlan(ServicePlan plan)
    {
        AppDialogs.Confirm(this,plan.Template?T("Удалить шаблон?","Видалити шаблон?"):T("Удалить сценарий?","Видалити сценарій?"),
            "«"+plan.Name+"». "+T("Файлы и очередь сохранятся.","Файли й черга збережуться."),()=>{
                state.Plans.Remove(plan);
                if(plan.Id==state.ActivePlan){state.ActivePlan=state.Plans.Find(p=>!p.Template)?.Id;selectedStep=null;}
                RefreshPlan();
            },state.Language=="uk");
    }
    Window PlanForm(string title,StackPanel form,Func<bool> accept,string label,int height)
    {
        var buttons=new WrapPanel{HorizontalAlignment=HorizontalAlignment.Right,Margin=new Thickness(0,10,0,0)};
        var save=Button(label,()=>{});
        save.Style=(Style)FindResource("AccentButton");save.Tag="PlanAccept";save.IsDefault=true;
        var cancel=Button(T("Отмена","Скасувати"),()=>{});cancel.IsCancel=true;
        buttons.Children.Add(cancel);buttons.Children.Add(save);form.Children.Add(buttons);
        var dialog=TelegramDialog(title,new ScrollViewer{Content=form,VerticalScrollBarVisibility=ScrollBarVisibility.Auto,
            HorizontalScrollBarVisibility=ScrollBarVisibility.Disabled},550,height);
        save.Click+=(_,_)=>{if(accept())dialog.DialogResult=true;};
        return dialog;
    }
    void PlanDialog(ServicePlan? source=null,bool template=false,bool rename=false)
    {
        string title=rename?T("Переименовать сценарий","Перейменувати сценарій"):template?
            T("Сохранить шаблон","Зберегти шаблон"):T("Новый сценарий","Новий сценарій");
        var form=Stack(Text(T("Название","Назва")));
        var name=new TextBox{MaxLength=100,Tag="PlanName",Text=rename?source!.Name:
            ServicePlans.Unique(state,source?.Name??T("Новое служение","Нове служіння"),template)};
        form.Children.Add(name);
        if(!rename&&!template&&(source==null||source.Template))
        {
            var templates=ServicePlans.Examples(state.Language=="uk").Concat(state.Plans.Where(p=>p.Template)).ToList();
            var choices=new ComboBox{Tag="PlanTemplates",Margin=new Thickness(3)};
            choices.Items.Add(T("Пустой сценарий","Порожній сценарій"));
            foreach(var item in templates)choices.Items.Add(item);
            choices.SelectedIndex=source==null?0:1+templates.FindIndex(s=>s.Id==source.Id||s.Name==source.Name);
            string suggested=name.Text;
            choices.SelectionChanged+=(_,_)=>{
                source=choices.SelectedItem as ServicePlan;
                var updated=ServicePlans.Unique(state,source?.Name??T("Новое служение","Нове служіння"));
                if(name.Text==suggested)name.Text=updated;
                suggested=updated;
            };
            form.Children.Add(Text(T("Шаблон","Шаблон")));form.Children.Add(choices);
        }
        var error=Text("",true);
        form.Children.Add(Text(T("Изменения сохраняются автоматически.","Зміни зберігаються автоматично."),true));form.Children.Add(error);
        bool Save()
        {
            string value=name.Text.Trim();
            if(value==""||state.Plans.Any(p=>p.Template==template&&(!rename||p!=source)&&string.Equals(p.Name,value,StringComparison.OrdinalIgnoreCase)))
            {error.Text=T("Введите уникальное название","Введіть унікальну назву");return false;}
            if(rename){source!.Name=value;RefreshPlan();}
            else
            {
                ServicePlans.Create(state,value,source,template);
                if(!template)selectedStep=null;
                RefreshPlan();
                if(template)status.Text=T("Шаблон сохранён · ","Шаблон збережено · ")+value;
            }
            return true;
        }
        var dialog=PlanForm(title,form,Save,T("Сохранить","Зберегти"),360);
        dialog.Loaded+=(_,_)=>{name.Focus();name.SelectAll();};dialog.ShowDialog();
    }

    MaterialItem[] PickPlanFiles(Window owner)
    {
        var dialog=new OpenFileDialog{Multiselect=true,Filter=MaterialPickerFilter};
        if(dialog.ShowDialog(owner)!=true)return [];
        try{return dialog.FileNames.Select(ServicePlans.FileItem).ToArray();}
        catch(NotSupportedException e){AppDialogs.Message(owner,T("Неподдерживаемый файл","Непідтримуваний файл"),e.Message,state.Language=="uk");return [];}
    }
    void StepDialog(ServicePlan plan,ServiceStep? existing=null)
    {
        if(!state.Plans.Contains(plan))return;
        var step=new ServiceStep{Items=existing?.Items.ToList()??[],Position=existing?.Position??0};
        var name=new TextBox{Text=existing?.Title??"",MaxLength=512,Tag="StepTitle"};
        var note=new TextBox{Text=existing?.Note??"",MaxLength=4096,Tag="StepNote",AcceptsReturn=true,TextWrapping=TextWrapping.Wrap,
            MinHeight=80,MaxHeight=140,VerticalScrollBarVisibility=ScrollBarVisibility.Auto};
        var form=Stack(Text(T("Название пункта","Назва пункту")),name,Text(T("Заметка оператора · только на компьютере","Нотатка оператора · лише на комп’ютері")),note,
            Text(T("Материалы по порядку","Матеріали за порядком")));
        var list=new ListBox{Height=140,Tag="StepItems"};
        ScrollViewer.SetHorizontalScrollBarVisibility(list,ScrollBarVisibility.Disabled);
        void Refresh(int index)
        {
            list.Items.Clear();
            foreach(var item in step.Items)
            {
                string label=MaterialKinds[(int)item.Kind]+"   ·   "+item.Title;
                if(item.Kind<MaterialKind.YouTube&&!File.Exists(item.Source))label="⚠ "+label;
                list.Items.Add(new ListBoxItem{Content=new TextBlock{Text=label,TextWrapping=TextWrapping.Wrap},ToolTip=item.Source!=""?item.Source:item.Title});
            }
            if(step.Items.Count>0){list.SelectedIndex=Math.Clamp(index,0,step.Items.Count-1);list.ScrollIntoView(list.SelectedItem);}
        }
        void Add(IEnumerable<MaterialItem> items)
        {
            foreach(var item in items)
            {
                step.Items.Add(ServicePlans.Copy(item));
                if(string.IsNullOrWhiteSpace(name.Text))name.Text=item.Title;
            }
            Refresh(step.Items.Count-1);
        }
        void Move(int delta)
        {
            int i=list.SelectedIndex;if(i<0)return;
            ServicePlans.MoveItem(step,step.Items[i],i+delta);Refresh(i+delta);
        }
        Refresh(step.Position);form.Children.Add(list);
        var actions=new WrapPanel();Window? dialog=null;
        actions.Children.Add(Button(T("＋ Файлы","＋ Файли"),()=>Add(PickPlanFiles(dialog!))));
        if(materialList.SelectedItems.Count>0)
            actions.Children.Add(Button(T("＋ Выбранные материалы","＋ Вибрані матеріали"),()=>Add(PickedMaterials().OrderBy(m=>materialList.Items.IndexOf(m)).Select(m=>m.Item))));
        actions.Children.Add(Button("↑",()=>Move(-1)));actions.Children.Add(Button("↓",()=>Move(1)));
        actions.Children.Add(Button(T("Убрать","Прибрати"),()=>{
            int i=list.SelectedIndex;if(i<0)return;
            ServicePlans.RemoveItem(step,step.Items[i]);Refresh(i);
        }));
        form.Children.Add(actions);
        var error=Text(T("Пункт можно оставить без материала.","Пункт можна залишити без матеріалу."),true);form.Children.Add(error);
        bool Save()
        {
            if(string.IsNullOrWhiteSpace(name.Text)){error.Text=T("Введите название","Введіть назву");return false;}
            var result=existing??step;
            result.Items=step.Items;result.Position=step.Position;result.Title=name.Text.Trim();result.Note=note.Text.Trim();
            if(existing==null)plan.Steps.Add(result);
            RefreshPlan(result);return true;
        }
        dialog=PlanForm(existing==null?T("Новый пункт","Новий пункт"):T("Изменить пункт","Змінити пункт"),form,Save,T("Сохранить","Зберегти"),610);
        dialog.Loaded+=(_,_)=>{name.Focus();name.SelectAll();};dialog.ShowDialog();
    }
}
