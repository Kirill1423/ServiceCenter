// SPDX-License-Identifier: GPL-3.0-only
using System.IO;
using System.Windows.Controls;
using ServiceCenter.Comparison;

namespace ServiceCenter;
public sealed partial class MainWindow
{
    MaterialChannel? materialChannel;
    CancellationTokenSource? transferLifetime;
    Task? remoteTransfers;
    bool TransferReady=>materialChannel?.Connected==true;
    string InboxPath()=>Path.Combine(MaterialDirectory,"Полученные");

    async Task ListenMaterials(MaterialChannel channel,CancellationToken token)
    {
        channel.CommitPlan=ReceivePlan;
        try
        {
            await Dispatcher.InvokeAsync(()=>{
                if(token.IsCancellationRequested||closingWindow)return;
                materialChannel=channel;refreshComparisonSettings?.Invoke();
            });
            await Task.Run(()=>channel.Run(token),token).ConfigureAwait(false);
        }
        catch(Exception ex)when(ex is not OutOfMemoryException)
        {
            // A failed transfer also interrupts the stream. Reconnect with the same current session code.
        }
        finally
        {
            channel.Close();
            if(!Dispatcher.HasShutdownStarted)await Dispatcher.InvokeAsync(()=>{
                if(materialChannel!=channel)return;
                materialChannel=null;
                if(closingWindow)return;
                refreshComparisonSettings?.Invoke();
                if(!ComputerMode&&!token.IsCancellationRequested)status.Text=T("Обмен прерван. Подключитесь заново в настройках сравнения.",
                    "Обмін перервано. Підключіться знову в налаштуваннях порівняння.");
            });
        }
    }
    Task<bool> ReceiveMaterial(MaterialItem item)=>Dispatcher.InvokeAsync(()=>KeepIncoming(item)).Task;
    bool KeepIncoming(MaterialItem item)
    {
        if(closingWindow)return false;
        var previous=state.IncomingFolder;
        var folder=state.Categories.FirstOrDefault(c=>c.Id==previous&&MaterialCatalog.Visible(state,c));
        bool create=folder==null;
        if(folder==null)
        {
            folder=new(){Name=T("Полученные","Отримані"),Icon=7,Color=0};
            state.Categories.Add(folder);state.IncomingFolder=folder.Id;
        }
        var match=MaterialCatalog.Find(state,item);
        if(item.Kind is MaterialKind.Note or MaterialKind.Announcement)
            match=state.Materials.FirstOrDefault(m=>m.Kind==item.Kind&&m.Title==item.Title&&m.Body==item.Body&&m.Folders.Contains(folder.Id));
        var existing=match?.Folders.Contains(folder.Id)==true;
        var verses=match?.ReceivedVerses;
        var stored=MaterialCatalog.Keep(state,match??item,folder.Id);
        if(stored.Kind==MaterialKind.Scripture)stored.ReceivedVerses=item.ReceivedVerses;
        if(!TryPersist())
        {
            if(match==null)state.Materials.Remove(stored);
            else{if(!existing)stored.Folders.Remove(folder.Id);stored.ReceivedVerses=verses;}
            if(create){state.Categories.Remove(folder);state.IncomingFolder=previous;}
            return false;
        }
        if(create)RefreshFolders();
        if(selectedCategory==null||selectedCategory==folder.Id)RefreshMaterials();
        status.Text=T("Получено · ","Отримано · ")+stored.Title;
        ShowNotice(NoticeLevel.Success,T("Материалы · ","Матеріали · ")+folder.Name,stored.Title,
            actionLabel:T("К папке","До папки"),action:()=>SelectFolder(folder.Id));
        return true;
    }
    void TransferSettings()
    {
        if(center.Content!=settingsRoot||settingsRoot==null)Settings();
        SelectSettingsCategory("comparison");
    }
    MaterialItem PrepareMaterial(MaterialItem item)
    {
        if(!MaterialPacket.Allowed(item,state))throw new InvalidDataException(T("Этот материал исключён из обмена.","Цей матеріал вилучено з обміну."));
        var copy=new MaterialItem{Kind=item.Kind,Title=item.Title,Body=item.Body,Source=item.Source};
        if(item.Kind==MaterialKind.Scripture)
        {
            copy.Translation=item.Translation;copy.Places=item.Places.ToList();
            copy.ReceivedVerses=ScriptureRows(item).Select(row=>new MaterialVerse(row.Reference,row.Primary)).ToArray();
        }
        return copy;
    }
    async Task<int> SendMaterials(MaterialItem[] items,CancellationToken token=default)
    {
        if(materialChannel is not {Connected:true} channel)
        {
            ShowNotice(NoticeLevel.Warning,T("Нет связи со вторым компьютером","Немає зв’язку з іншим комп’ютером"),
                T("Подключите оба ПК для обмена материалами.","Підключіть обидва ПК для обміну матеріалами."),
                actionLabel:T("Настройки","Налаштування"),action:TransferSettings);
            return 0;
        }
        int done=0;
        string problem="";
        for(int i=0;i<items.Length;i++)
        {
            if(closingWindow||token.IsCancellationRequested||!channel.Connected)break;
            var item=items[i];string label=$"{i+1} / {items.Length}   ·   {item.Title}";
            status.Text=T("Отправка · ","Надсилання · ")+label;
            try
            {
                var copy=PrepareMaterial(item);
                var progress=new Progress<int>(p=>{if(!closingWindow&&p<100)status.Text=label+"   ·   "+p+"%";});
                await Task.Run(()=>channel.Send(copy,token,progress),token);
                done++;
            }
            catch(Exception ex){problem=item.Title+" · "+ex.Message;}
        }
        if(!closingWindow)
        {
            status.Text=T("Доставлено · ","Доставлено · ")+done+" / "+items.Length;
            if(done!=items.Length)ShowNotice(NoticeLevel.Warning,status.Text,problem==""?T("Проверьте подключение.","Перевірте підключення."):problem);
            else ShowNotice(NoticeLevel.Success,status.Text,T("На другом ПК откройте «Материалы → Полученные».","На іншому ПК відкрийте «Матеріали → Отримані»."));
        }
        return done;
    }
    static MaterialItem SongMaterial(string path)=>new(){Kind=MaterialKind.Presentation,Title=Path.GetFileNameWithoutExtension(path),Source=path};
    async Task SendPaired(List<SongResult> results,CancellationToken token,TextBlock line)
    {
        if(!state.SendPairedSongs||token.IsCancellationRequested)return;
        var files=results.Where(r=>r.File!=null&&r.Key==state.ComparisonPrimary).Select(r=>r.File!).ToArray();
        if(files.Length==0)return;
        string summary=line.Text;
        if(!TransferReady)
        {
            line.Text=summary+T("   ·   Нет связи. Обе версии сохранены здесь.","   ·   Немає зв’язку. Обидві версії збережено тут.");
            return;
        }
        var pending=files.Select(SongMaterial).ToArray();
        if(pending.Length==0)return;
        line.Text=T("Передаю на другой компьютер…","Передаю на інший комп’ютер…");
        int sent=await SendMaterials(pending,token);
        line.Text=summary+T("   ·   Доставлено ","   ·   Доставлено ")+sent+" / "+pending.Length;
    }
}
