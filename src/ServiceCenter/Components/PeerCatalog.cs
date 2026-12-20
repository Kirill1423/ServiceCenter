// SPDX-License-Identifier: GPL-3.0-only
using System.IO;
using System.Windows;
using System.Windows.Controls;
using ServiceCenter.Assistant;
using ServiceCenter.Components;
using ServiceCenter.Computers;

namespace ServiceCenter;

public sealed partial class MainWindow
{
    // The peer names a built-in item, never a URL, command line, filename or model name.
    static readonly (ServiceAction Id,string Title,ComponentPackage? Package,string? Model,long Bytes)[] peerItems=[
        (ServiceAction.Engine,"Ollama",ComponentPackage.Engine,null,ComponentPackage.Engine.Length),
        (ServiceAction.QwenSmall,"Qwen3.5 · 4B",null,LocalModel.Small,3300000000),
        (ServiceAction.QwenLarge,"Qwen3.5 · 9B",null,LocalModel.Large,6600000000),
        (ServiceAction.QwenLegacy,"Qwen3 · 1.7B",null,LocalModel.Legacy,1400000000),
        (ServiceAction.Speech,"Whisper Tiny",ComponentPackage.Speech,null,ComponentPackage.Speech.Length),
        (ServiceAction.Base,"Whisper Base",ComponentPackage.Base,null,ComponentPackage.Base.Length),
        (ServiceAction.Small,"Whisper Small",ComponentPackage.Small,null,ComponentPackage.Small.Length)
    ];
    Action? renderPeerCatalog;
    bool inspected,catalogFailed;
    int present,partial;
    ServiceAction? remoteInstall;
    static int ItemBit(ServiceAction action)=>1<<(int)action;
    bool BlockInstall=>ServiceRunning||fetchingSetup||loadingModel||changingSpeech||modelJob!=null||!AssistantIdle||closingWindow;
    CatalogState? CatalogSnapshot()
    {
        if(!inspected&&remoteInstall==null&&!catalogFailed)return null;
        var percent=componentProgress is {Total:>0} p?(int)Math.Clamp(p.Done*100d/p.Total,0,100):-1;
        return new(present,partial,inventory.Online,BlockInstall||componentJob!=null,remoteInstall,percent,catalogFailed);
    }
    void InspectCatalog()
    {
        int installed=0,pending=0;
        var files=Packages;
        foreach(var item in peerItems)
        {
            if(item.Package is {} p)
            {
                if(files.Version(p)==p.Version||item.Id==ServiceAction.Engine&&(inventory.Online||File.Exists(ExistingEngine)))
                    installed|=ItemBit(item.Id);
                if(files.Pending(p)>0)pending|=ItemBit(item.Id);
            }
            else if(inventory.Models.ContainsKey(item.Model!))installed|=ItemBit(item.Id);
        }
        present=installed;partial=pending;inspected=true;
    }
    void FinishCatalogJob(CancellationTokenSource job,bool succeeded)
    {
        if(remoteInstall!=null)catalogFailed=!succeeded&&!job.IsCancellationRequested;
        remoteInstall=null;
        if(inspected||computerPair is {Primary:false,Saved:true})
            try{InspectCatalog();}catch(Exception){catalogFailed=true;inspected=false;}
    }
    void RemoteComponent(ServiceAction action)
    {
        if(action==ServiceAction.CancelInstall)
        {
            if(remoteInstall!=null)componentJob?.Cancel();
            return;
        }
        if(componentJob!=null||closingWindow){serviceIssue=ServiceIssue.Busy;return;}
        catalogFailed=false;
        if(action==ServiceAction.Inventory)
        {
            remoteInstall=action;
            RunComponent(T("Проверка компонентов","Перевірка компонентів"),async ct=>inventory=await ComponentEngine.Detect(ct),true);
            return;
        }
        if(!inspected||BlockInstall){serviceIssue=ServiceIssue.Busy;return;}
        var item=peerItems.FirstOrDefault(x=>x.Id==action);
        if(item.Title==null)return;
        if(item.Package!=null&&action!=ServiceAction.Engine&&(managedSpeech||Running(recognizerProcess)))
        {serviceIssue=ServiceIssue.Busy;return;}
        try{InspectCatalog();}catch(Exception){catalogFailed=true;return;}
        if((present&ItemBit(action))!=0)
        {
            if(action==ServiceAction.Engine&&!inventory.Online)
            {
                remoteInstall=action;RunComponent("Ollama",LaunchEngine);
            }
            return;
        }
        if(item.Package is {} package)
        {
            remoteInstall=action;InstallComponent(package,item.Title);
        }
        else if(inventory.Online&&item.Model is {} model)
        {
            remoteInstall=action;PullComponent(model);
        }
        else catalogFailed=true;
    }
    void PeerCatalog(StackPanel form,string peer)
    {
        var box=new StackPanel{Margin=new Thickness(0,0,0,12)};
        form.Children.Add(box);
        var line=new DockPanel();
        var scan=Button(T("Проверить","Перевірити"),()=>ServiceButton(ServiceAction.Inventory));
        scan.Tag="ScanPeer";DockPanel.SetDock(scan,Dock.Right);line.Children.Add(scan);
        line.Children.Add(new TextBlock{Text=peer+T(" · второй ПК"," · другий ПК"),Style=(Style)FindResource("SectionHeading")});
        box.Children.Add(line);
        var status=Text("",true);status.Tag="PeerCatalogStatus";box.Children.Add(status);
        var list=new StackPanel();box.Children.Add(list);
        var buttons=new List<(ServiceAction Id,Button Button)>();
        foreach(var item in peerItems)
        {
            var row=new DockPanel{Margin=new Thickness(2,2,2,2)};
            var button=Button("",()=>ServiceButton(item.Id));
            button.Tag="PeerInstall:"+item.Id;DockPanel.SetDock(button,Dock.Right);row.Children.Add(button);
            var label=item.Id==ServiceAction.Speech?T("Распознавание · ","Розпізнавання · ")+item.Title:item.Title;
            row.Children.Add(Text(label+"   ·   ≈ "+ComponentSize(item.Bytes)));
            list.Children.Add(row);buttons.Add((item.Id,button));
        }
        var cancel=Button(T("Отменить загрузку на втором ПК","Скасувати завантаження на другому ПК"),()=>ServiceButton(ServiceAction.CancelInstall));
        cancel.Tag="CancelPeerInstall";box.Children.Add(cancel);
        var local=new TextBlock{Text=T("Этот компьютер","Цей комп’ютер"),Style=(Style)FindResource("SectionHeading")};
        form.Children.Add(local);
        void Render()
        {
            var cat=peerServices?.Catalog;
            bool active=computerOnline&&peerServices!=null&&pendingOrder==null;
            scan.IsEnabled=active&&cat?.Running==null;
            list.IsEnabled=active&&cat!=null&&!cat.Locked;
            list.Visibility=cat==null?Visibility.Collapsed:Visibility.Visible;
            cancel.Visibility=cat?.Running is not null and not ServiceAction.Inventory?Visibility.Visible:Visibility.Collapsed;
            cancel.IsEnabled=active;
            status.Text=!computerOnline?T("Нет связи","Немає зв’язку"):peerServices==null?T("Обновите второй ПК.","Оновіть другий ПК."):
                pendingOrder!=null||cat?.Running==ServiceAction.Inventory?T("Проверяем…","Перевіряємо…"):
                cat==null?T("Нажмите «Проверить», чтобы выбрать компоненты второго ПК.","Натисніть «Перевірити», щоб вибрати компоненти другого ПК."):
                cat.Running!=null?T("Загрузка на втором ПК","Завантаження на другому ПК")+(cat.Percent<0?"…":" · "+cat.Percent+"%"):
                cat.Failed?T("Проверьте место, сеть и сообщение на втором ПК.","Перевірте місце, мережу й повідомлення на другому ПК."):
                cat.Locked||peerServices.Issue==ServiceIssue.Busy?T("Второй ПК занят. Повторите проверку.","Другий ПК зайнятий. Повторіть перевірку."):
                T("Установка на втором ПК. Для Qwen сначала запустите Ollama.","Установлення на другому ПК. Для Qwen спочатку запустіть Ollama.");
            if(cat==null)return;
            foreach(var (id,button) in buttons)
            {
                bool installed=(cat.Present&ItemBit(id))!=0;
                bool engine=id==ServiceAction.Engine&&installed&&!cat.Online;
                bool model=id is ServiceAction.QwenSmall or ServiceAction.QwenLarge or ServiceAction.QwenLegacy;
                button.Content=engine?T("Запустить","Запустити"):installed?T("Установлено","Установлено"):
                    (cat.Partial&ItemBit(id))!=0?T("Продолжить","Продовжити"):T("Установить","Установити");
                button.IsEnabled=active&&!cat.Locked&&!ServiceRunning&&(engine||!installed)&&(!model||cat.Online);
            }
        }
        renderPeerCatalog=Render;Render();
    }
}
