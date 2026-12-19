// SPDX-License-Identifier: GPL-3.0-only
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using ServiceCenter.Telegram.Unigram;

namespace ServiceCenter;
public sealed partial class MainWindow
{
    MaterialRow[] PickedMaterials()=>materialList.SelectedItems.OfType<MaterialRow>().ToArray();
    static bool Queueable(MaterialRow row)=>row.Item.Kind is MaterialKind.Presentation or MaterialKind.Pdf;
    void QueueMaterials()
    {
        int count=0;
        foreach(var row in PickedMaterials().Where(Queueable))
            if(File.Exists(row.Item.Source)){state.SongQueue.Add(row.Item.Source);count++;}
        if(count>0){RefreshQueue();Persist();CloseSearch();}
        status.Text=T("Добавлено в очередь · ","Додано до черги · ")+count;
    }
    void AssignSong(string path,Guid folder)
    {
        if(!File.Exists(path)||!LibraryService.Supported(path))return;
        var item=new MaterialItem{Source=path,Title=Path.GetFileNameWithoutExtension(path),Kind=MaterialFiles.Classify(path)};
        MaterialCatalog.Keep(state,item,folder);Persist();
    }
    void AssignMaterials(IEnumerable<MaterialRow> rows,Guid? folder)
    {
        foreach(var row in rows)MaterialCatalog.Keep(state,row.Item,folder);
        Persist();RefreshMaterials();
        status.Text=T("Материалы добавлены","Матеріали додано");
    }
    void UnlinkMaterials(MaterialRow[] rows,Guid folder)
    {
        foreach(var row in rows)
        {
            row.Item.Folders.Remove(folder);
            if(row.InLibrary)library.Membership(row.Item.Source,folder,false);
            CurrentOrder.Remove(row.Item.Key);
        }
        Persist();RefreshMaterials();
    }
    void RemoveMaterials(MaterialRow[] rows)
    {
        AppDialogs.Confirm(this,T("Убрать из материалов?","Прибрати з матеріалів?"),
            T("Записи исчезнут из всех папок. Текстовые заметки и объявления будут удалены. Файлы на диске сохранятся.",
              "Записи зникнуть з усіх папок. Текстові нотатки й оголошення буде видалено. Файли на диску збережуться."),()=>{
                foreach(var row in rows)
                {
                    if(row.InLibrary)library.Delete(row.Item.Source);
                    state.Materials.Remove(row.Item);
                    state.MaterialOrder.Remove(row.Item.Key);
                    foreach(var c in state.Categories)c.MaterialOrder.Remove(row.Item.Key);
                }
                RefreshLibrary();Persist();
            },state.Language=="uk");
    }
    void PinMaterial(MaterialRow row)
    {
        var item=MaterialCatalog.Keep(state,row.Item,null);
        item.Pinned=!item.Pinned;Persist();RefreshMaterials();FilterMaterials(item.Key);
    }
    void OrderMaterial(MaterialRow row,int delta)
    {
        int target=materialList.Items.IndexOf(row)+delta;
        if(target>=0&&target<materialList.Items.Count)MoveMaterial(row,(MaterialRow)materialList.Items[target]);
    }
    void MoveMaterial(MaterialRow row,MaterialRow target)
    {
        if(row.Pinned!=target.Pinned){status.Text=T("Закреплённые материалы остаются сверху","Закріплені матеріали залишаються вгорі");return;}
        var order=CurrentOrder;
        var existing=order.ToHashSet(StringComparer.Ordinal);
        foreach(var visible in materialRows)if(existing.Add(visible.Item.Key))order.Add(visible.Item.Key);
        MaterialCatalog.Move(order,materialList.Items.Cast<MaterialRow>().ToList(),row,target);
        RefreshMaterials();FilterMaterials(row.Item.Key);Persist();
    }
    void MaterialMenu(ContextMenu menu)
    {
        menu.Items.Clear();
        var selected=PickedMaterials();
        if(materialList.SelectedItem is not MaterialRow row||selected.Length==0)
        {MaterialChoice(menu,T("Добавить файлы…","Додати файли…"),PickMaterials);return;}
        var item=row.Item;
        if(selected.Length==1)
        {
            MaterialChoice(menu,T("Предпросмотр","Перегляд"),PreviewMaterial);
            if(item.Kind is MaterialKind.Music or MaterialKind.Video or MaterialKind.YouTube)MusicSourceMenu(menu,item.Source,true);
            if(item.Kind==MaterialKind.Presentation)
            {
                MaterialChoice(menu,T("Открыть в PowerPoint","Відкрити в PowerPoint"),async()=>{
                    try{await LaunchPowerPoint(item.Source);}catch(Exception ex){ReportError("PowerPoint",ex);}});
                if(row.InLibrary)MaterialChoice(menu,T("Текст и свойства песни","Текст і властивості пісні"),()=>ShowSong(item.Source));
            }
            if(item.Kind is MaterialKind.YouTube or MaterialKind.Note or MaterialKind.Announcement)
                MaterialChoice(menu,T("Изменить…","Змінити…"),()=>MaterialEditor(item.Kind,item));
            MaterialChoice(menu,item.Pinned?T("Открепить","Відкріпити"):T("Закрепить в избранном","Закріпити в обраному"),()=>PinMaterial(row));
            MaterialChoice(menu,T("Отправить в Telegram…","Надіслати в Telegram…"),()=>_=ShareItem(item));
        }
        var picked=selected.OrderBy(m=>materialList.Items.IndexOf(m)).Select(m=>m.Item).ToArray();
        MaterialChoice(menu,T("В сценарий","До сценарію"),()=>AddToPlan(picked)).Tag="AddToPlan";
        if(ServicePlans.Active(state) is {} plan&&SelectedStep(plan) is {} step)
            MaterialChoice(menu,T("В пункт «","До пункту «")+step.Title+"»",()=>AddToPlan(picked,step));
        var exchange=selected.Where(row=>Comparison.MaterialPacket.Allowed(row.Item,state)).Select(row=>row.Item).ToArray();
        if(exchange.Length>0)
        {
            var label=T("Отправить на другой ПК","Надіслати на інший ПК");
            if(selected.Length>1)label+="  ·  "+exchange.Length+" / "+selected.Length;
            MaterialChoice(menu,label,()=>_=SendMaterials(exchange)).Tag="SendMaterialsToComputer";
        }
        if(selected.All(x=>x.Item.Kind==MaterialKind.Presentation))
            MaterialChoice(menu,T("Преобразовать песни…","Перетворити пісні…"),()=>SongWorkbench(selected.Select(x=>x.Item.Source).ToArray()));
        if(selected.All(Queueable))MaterialChoice(menu,T("В очередь песен","До черги пісень"),QueueMaterials);
        var foldersMenu=new MenuItem{Header=T("Добавить в папку","Додати до папки")};
        foreach(var folder in VisibleFolders())MaterialChoice(foldersMenu,MaterialCatalog.Breadcrumb(state,folder),()=>AssignMaterials(selected,folder.Id));
        if(foldersMenu.Items.Count!=0)menu.Items.Add(foldersMenu);
        if(selected.Length==1)
        {
            var order=new MenuItem{Header=T("Порядок","Порядок")};
            MaterialChoice(order,T("Вверх","Угору"),()=>OrderMaterial(row,-1));
            MaterialChoice(order,T("Вниз","Униз"),()=>OrderMaterial(row,1));
            MaterialChoice(order,T("Сбросить ручную сортировку","Скинути ручне сортування"),()=>{CurrentOrder.Clear();RefreshMaterials();Persist();});
            menu.Items.Add(order);
        }
        menu.Items.Add(new Separator());
        if(selectedCategory is Guid folderId)MaterialChoice(menu,T("Убрать из папки","Прибрати з папки"),()=>UnlinkMaterials(selected,folderId));
        else MaterialChoice(menu,T("Убрать из материалов…","Прибрати з матеріалів…"),()=>RemoveMaterials(selected));
    }
    void WireMaterials()
    {
        var menu=new ContextMenu();
        menu.Opened+=(_,_)=>MaterialMenu(menu);materialList.ContextMenu=menu;
        ListBoxItem? Hit(object source)=>source is DependencyObject obj?ItemsControl.ContainerFromElement(materialList,obj) as ListBoxItem:null;
        materialList.PreviewMouseRightButtonDown+=(_,e)=>{
            if(Hit(e.OriginalSource) is {IsSelected:false} item)materialList.SelectedItem=item.Content;
        };
        materialList.MouseDoubleClick+=(_,e)=>{
            if(e.ChangedButton!=MouseButton.Left||Hit(e.OriginalSource)?.Content is not MaterialRow row)return;
            if(Queueable(row))QueueMaterials();else PreviewMaterial();e.Handled=true;
        };
        materialList.PreviewKeyDown+=(_,e)=>{
            if(e.Key==Key.Enter){PreviewMaterial();e.Handled=true;}
            if(Keyboard.Modifiers==ModifierKeys.Control&&e.Key is Key.Up or Key.Down&&materialList.SelectedItem is MaterialRow row)
            {OrderMaterial(row,e.Key==Key.Up?-1:1);e.Handled=true;}
        };
        MaterialRow? origin=null;
        materialList.PreviewMouseLeftButtonDown+=(_,e)=>{dragStart=e.GetPosition(this);origin=Hit(e.OriginalSource)?.Content as MaterialRow;};
        materialList.MouseMove+=(_,e)=>{
            if(e.LeftButton!=MouseButtonState.Pressed||origin==null)return;
            var p=e.GetPosition(this);
            if(Math.Abs(p.X-dragStart.X)<SystemParameters.MinimumHorizontalDragDistance&&Math.Abs(p.Y-dragStart.Y)<SystemParameters.MinimumVerticalDragDistance)return;
            var row=origin;origin=null;
            var data=new DataObject("ServiceCenterMaterial",row);
            if(Queueable(row))data.SetData("ServiceCenterSong",row.Item.Source);
            DragDrop.DoDragDrop(materialList,data,DragDropEffects.Move|DragDropEffects.Copy);
        };
    }
    static void MaterialDragOver(DragEventArgs e)
    {
        e.Effects=e.Data.GetDataPresent("ServiceCenterMaterial")?DragDropEffects.Move:
            e.Data.GetDataPresent(DataFormats.FileDrop)||e.Data.GetDataPresent("ServiceCenterSong")?DragDropEffects.Copy:DragDropEffects.None;
        e.Handled=true;
    }
    void MaterialDrop(DragEventArgs e,Guid? destination)
    {
        e.Handled=true;
        if(e.Data.GetDataPresent(DataFormats.FileDrop)&&e.Data.GetData(DataFormats.FileDrop) is string[] paths)
        {_=ImportMaterials(paths,destination);return;}
        if(e.Data.GetData("ServiceCenterMaterial") is MaterialRow row)
        {
            var hit=ItemsControl.ContainerFromElement(materialList,e.OriginalSource as DependencyObject) as ListBoxItem;
            if(hit?.Content is MaterialRow target)MoveMaterial(row,target);
            else if(destination.HasValue)AssignMaterials([row],destination);
            return;
        }
        if(e.Data.GetData("ServiceCenterSong") is string path&&LibraryService.Supported(path))_=ImportMaterials([path],destination);
    }
    async Task ShareItem(MaterialItem item)
    {
        try
        {
            if(unigramProcess?.Commands==null||telegram?.Ready!=true)throw new InvalidOperationException(TL("Сначала войдите в Telegram."));
            string? text=item.Kind switch{
                MaterialKind.Scripture=>BibleCopyText(ScriptureRows(item)),
                MaterialKind.YouTube=>item.Source,
                MaterialKind.Note or MaterialKind.Announcement=>item.Body,
                _=>null};
            if(text?.Length>4096)throw new InvalidOperationException(T("В сообщении больше 4096 символов","У повідомленні понад 4096 символів"));
            if(text==null&&!File.Exists(item.Source))throw new FileNotFoundException(item.Title);
            if(!Layout.TelegramVisible)ToggleWorkspacePanel("telegram");
            if(assistantOpen)OpenAssistant(false);
            await unigramProcess.Commands.Send("shareMaterial",new ShareMaterial(text==null?item.Source:null,text),telegramLifetime.Token);
            status.Text=T("Выберите получателя справа","Виберіть одержувача праворуч");
        }
        catch(Exception ex){ReportError("Telegram",ex);}
    }
}

