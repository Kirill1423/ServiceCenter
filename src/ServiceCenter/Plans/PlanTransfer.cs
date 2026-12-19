// SPDX-License-Identifier: GPL-3.0-only
using System.Windows;
using System.Windows.Controls;
using ServiceCenter.Comparison;

namespace ServiceCenter;
public sealed partial class MainWindow
{
    bool sendingPlan;
    Task<bool> ReceivePlan(ServicePlan incoming)=>Dispatcher.InvokeAsync(()=>{
        if(closingWindow)return false;
        incoming.Name=ServicePlans.Unique(state,incoming.Name);
        Guid? previous=state.ActivePlan;
        state.Plans.Add(incoming);state.ActivePlan??=incoming.Id;
        if(!TryPersist()){state.Plans.Remove(incoming);state.ActivePlan=previous;return false;}
        if(state.PlanMode)RefreshPlan(persist:false);
        ShowNotice(NoticeLevel.Success,T("Получен сценарий","Отримано сценарій"),incoming.Name,
            actionLabel:T("Открыть","Відкрити"),action:()=>{if(state.Plans.Contains(incoming))SelectPlan(incoming);});
        return true;
    }).Task;
    void PlanTransferDialog(ServicePlan plan)
    {
        if(sendingPlan){status.Text=T("Передача сценария уже идёт","Передавання сценарію вже триває");return;}
        if(materialChannel is not {Connected:true,SupportsPlans:true} channel)
        {
            ShowNotice(NoticeLevel.Warning,TransferReady?T("Обновите обе программы до 0.27.0","Оновіть обидві програми до 0.27.0"):
                T("Нет связи со вторым компьютером","Немає зв’язку з іншим комп’ютером"),
                T("Подключите компьютеры для обмена материалами.","Підключіть комп’ютери для обміну матеріалами."),
                actionLabel:T("Настройки","Налаштування"),action:TransferSettings);return;
        }
        var notes=new CheckBox{Content=T("Включить заметки оператора","Додати нотатки оператора"),Margin=new Thickness(4,5,0,8),Tag="SendPlanNotes"};
        var list=new ListBox{Height=190};
        ScrollViewer.SetHorizontalScrollBarVisibility(list,ScrollBarVisibility.Disabled);
        var details=Text("",true);
        var view=Stack(Text(plan.Name),Text(T("Будет создана отдельная копия с исходным порядком пунктов. Музыка, отметки и управление показом останутся здесь.",
            "Буде створено окрему копію з початковим порядком пунктів. Музика, позначки та керування показом залишаться тут."),true),notes,list,details);
        PlanDraft? ready=null;
        void Update()
        {
            list.Items.Clear();ready=null;
            try
            {
                var draft=PlanDraft.Prepare(plan,state,notes.IsChecked==true,PrepareMaterial);
                foreach(var item in draft.Items)
                {
                    var row=new StackPanel{Margin=new Thickness(1)};
                    var title=Text(MaterialKinds[(int)item.Kind]+" · "+item.Title);
                    title.Margin=new Thickness(0);row.Children.Add(title);
                    if(item.Source!="")
                    {
                        var path=Text(item.Source,true);path.FontSize=12;path.Margin=new Thickness(0,2,0,0);
                        path.TextWrapping=TextWrapping.NoWrap;path.TextTrimming=TextTrimming.CharacterEllipsis;
                        row.Children.Add(path);row.ToolTip=item.Source;
                    }
                    list.Items.Add(row);
                }
                details.Text=T("Пунктов · ","Пунктів · ")+draft.Steps.Length+T("     Пропущено · ","     Пропущено · ")+draft.Skipped+
                    T("     Парных версий · ","     Парних версій · ")+draft.Paired;
                ready=draft;
            }
            catch(Exception ex){details.Text=T("Проверьте материал · ","Перевірте матеріал · ")+ex.Message;}
        }
        notes.Click+=(_,_)=>Update();Update();
        var dialog=PlanForm(T("Передать сценарий","Передати сценарій"),view,()=>ready!=null,T("Отправить","Надіслати"),540);
        if(dialog.ShowDialog()==true&&ready!=null)_=SendPlanCopy(channel,ready);
    }
    async Task SendPlanCopy(MaterialChannel channel,PlanDraft draft)
    {
        if(sendingPlan||channel!=materialChannel||!channel.Connected)return;
        sendingPlan=true;
        string label=T("Передача · ","Передавання · ")+draft.Name;
        status.Text=label;
        try
        {
            var progress=new Progress<int>(p=>{if(sendingPlan&&!closingWindow)status.Text=label+"  "+p+"%";});
            await Task.Run(()=>channel.SendPlan(draft,default,progress));
            if(closingWindow)return;
            status.Text=T("Сценарий доставлен · ","Сценарій доставлено · ")+draft.Name;
            ShowNotice(NoticeLevel.Success,status.Text,T("На другом ПК откройте вкладку «Сценарий».","На іншому ПК відкрийте вкладку «Сценарій»."));
        }
        catch(Exception e)
        {
            if(!closingWindow){status.Text=T("Доставка не подтверждена","Доставку не підтверджено");ReportError(status.Text,e);}
        }
        finally{sendingPlan=false;}
    }
}
