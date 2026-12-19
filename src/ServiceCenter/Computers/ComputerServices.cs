// SPDX-License-Identifier: GPL-3.0-only
using System.IO;
using System.Net;
using ServiceCenter.Assistant;
using ServiceCenter.Comparison;
using ServiceCenter.Computers;
using ServiceCenter.Speech;

namespace ServiceCenter;

public sealed partial class MainWindow
{
    ComputerPair? computerPair;
    bool computerOnline,computerBusy,computerDamaged;
    string computerError="",computerModelStatus="";
    string PairFile=>Path.Combine(store.DirectoryPath,"computers.dpapi");
    bool ComputerMode=>computerPair!=null||computerBusy||computerDamaged;
    CancellationTokenSource? computerLife;
    Task computerTask=Task.CompletedTask;
    Task? localSpeechPipe;
    SubtitleSnapshot? computerCaption;
    Action? refreshComputers;
    bool WaitingForModel=>computerPair is {Primary:true,Model:true}&&assistantPair==null;

    void InitComputerLink()
    {
        if(!File.Exists(PairFile))return;
        try
        {
            var saved=ComputerPair.Read(PairFile);
            if(saved.Primary!=state.ComparisonPrimary||state.Standalone)throw new InvalidDataException();
            StartComputer(saved);
        }
        catch{computerDamaged=true;RefreshComputerPages();}
    }
    void StartComputer(ComputerPair pair)
    {
        computerError="";
        computerPair=pair;
        RefreshComputerPages();
        computerLife=new();
        computerTask=RunComputer(pair,computerLife.Token);
    }
    async Task RunComputer(ComputerPair pair,CancellationToken token)
    {
        try
        {
            if(!pair.Primary&&pair.Captions)
            {
                speechReceiver=await Task.Run(()=>new SpeechReceiver(IPAddress.Loopback,0),token);
                localSpeechPipe=LocalSpeechLink.Serve(speechReceiver.Pairing,token);
                speechRevision=-1;
            }
            var link=new ComputerLink(pair,state.ComputerName,next=>{
                token.ThrowIfCancellationRequested();
                next.Save(PairFile);computerPair=next;RefreshComputerPages();
            });
            await link.Run(BeginServices,()=>new(comparisonHost?.Code,assistantRelay?.Code,
                    speechReceiver?.Buffer.Snapshot(),shareJournalActive),
                ReceiveServices,EndServices,online=>{computerOnline=online;refreshComputers?.Invoke();},token);
        }
        catch(Exception)when(token.IsCancellationRequested){}
        catch(Exception e)
        {
            if(computerPair?.Saved!=true)computerPair=null;
            computerError=e is TimeoutException?T("Срок кода истёк. Создайте новый код.","Термін коду минув. Створіть новий код."):
                T("Нет связи. Проверьте адрес, код и доступ в локальной сети.","Немає зв’язку. Перевірте адресу, код і доступ у локальній мережі.");
            RefreshComputerPages();
        }
    }
    async Task BeginServices(IPAddress ip,CancellationToken token)
    {
        computerModelStatus="";
        if(computerPair!.Primary)
        {
            var host=await Task.Run(()=>new ComparisonHost(ip,state.ComparisonPort==47634?0:state.ComparisonPort,[],Path.Combine(store.DirectoryPath,"comparison-cache")),token);
            host.ReceiveMaterials=(stream,plans,ct)=>ListenMaterials(new MaterialChannel(stream,InboxPath,ReceiveMaterial){SupportsPlans=plans},ct);
            comparisonHost=host;
        }
        else if(computerPair.Model)
        {
            try
            {
                var model=TrialModel(state.AssistantModel);
                var journal=computerPair.Journal?jarvisJournal:null;
                assistantRelay=await Task.Run(()=>new ModelRelay(ip,state.AssistantPort,model,journal),token);
                shareJournalActive=journal!=null;
            }
            catch(Exception)when(!token.IsCancellationRequested)
            {computerModelStatus=T("Не удалось открыть доступ к модели","Не вдалося відкрити доступ до моделі");}
        }
        RefreshComputerPages(false);
    }
    DateTime retryModel,retrySongs;
    async Task ReceiveServices(ComputerFrame frame,CancellationToken token)
    {
        if(!computerPair!.Primary&&frame.Songs!=null&&(remoteTransfers==null||remoteTransfers.IsCompleted)&&DateTime.UtcNow>=retrySongs)
        {
            retrySongs=DateTime.UtcNow.AddSeconds(5);
            try
            {
                await DisconnectComparison();
                var channel=await MaterialChannel.Connect(frame.Songs,InboxPath,ReceiveMaterial,token);
                if(token.IsCancellationRequested){channel.Close();return;}
                comparisonRemoteCode=frame.Songs;
                transferLifetime=new CancellationTokenSource();
                remoteTransfers=ListenMaterials(channel,transferLifetime.Token);
            }
            catch(Exception)when(!token.IsCancellationRequested){}
        }
        if(computerPair.Primary)
        {
            if(frame.Caption!=computerCaption)
            {
                computerCaption=frame.Caption==null?null:frame.Caption with{Text=SpeechProtocol.CleanText(frame.Caption.Text)};
                speechRevision=-1;
            }
            if(WaitingForModel&&frame.Model!=null&&DateTime.UtcNow>=retryModel&&AssistantIdle)
            {
                retryModel=DateTime.UtcNow.AddSeconds(12);
                try
                {
                    using var probe=CancellationTokenSource.CreateLinkedTokenSource(token);
                    probe.CancelAfter(4000);
                    var model=await ModelRelay.Probe(frame.Model,probe.Token);
                    bool share=computerPair.Journal&&frame.Journal&&model.Shared;
                    var page=share?await ModelRelay.Sync(frame.Model,new("read"),probe.Token):null;
                    token.ThrowIfCancellationRequested();
                    if(!AssistantIdle)return;
                    assistantPair=frame.Model;
                    if(page!=null){sharedPair=frame.Model;LoadConversation(page);}
                    computerModelStatus=model.Model;
                    RefreshComputerPages(false);RefreshAssistant();
                }
                catch(Exception)when(!token.IsCancellationRequested)
                {computerModelStatus=T("Модель недоступна. Проверьте Ollama на втором ПК.","Модель недоступна. Перевірте Ollama на другому ПК.");}
            }
        }
        refreshComputers?.Invoke();
    }
    bool AssistantIdle=>assistantWork==null&&conversations.Count==0&&pendingJournal.IsCompleted;
    async Task EndServices()
    {
        computerCaption=null;speechRevision=-1;
        retrySongs=retryModel=default;
        bool wasShared=sharedPair!=null;
        assistantPair=sharedPair=null;shareJournalActive=false;computerModelStatus="";
        if(wasShared&&!closingWindow)LoadConversation(jarvisJournal.Read());
        var relay=assistantRelay;assistantRelay=null;
        if(relay!=null)await relay.DisposeAsync();
        await CloseComparison();
        if(!closingWindow){RefreshComputerPages(false);RefreshAssistant();}
    }
    async Task StopComputer()
    {
        var life=computerLife;
        if(life==null)return;
        life.Cancel();
        await computerTask;
        if(localSpeechPipe!=null)
        {
            try{await localSpeechPipe;}catch(Exception){}
            localSpeechPipe=null;await StopSpeech();
        }
        computerLife=null;life.Dispose();
    }
}
