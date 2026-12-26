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
    PairPrompt? computerPrompt;
    string shortCode="";
    internal bool ComputerLoopbackOnly {get;init;}
    bool WaitingForModel=>computerPair is {Primary:true,Model:true}&&(assistantPair==null||computerModelFailed);
    bool awaitingConfirmation,computerModelFailed,checkingComputer;
    LinkReport? peerReport;
    int nextPing,replyPing;
    long computerFrames;
    string checkResult="";
    CancellationTokenSource? modelWatch;
    Task modelProbe=Task.CompletedTask;

    ComputerFrame OfferServices()=>new(comparisonHost?.Code,assistantRelay?.Code,
        speechReceiver?.Buffer.Snapshot(),shareJournalActive,
        new(computerPair!.Model,computerPair.Journal,assistantPair!=null&&!computerModelFailed,
            sharedPair!=null,TransferReady,nextPing,replyPing,computerModelFailed,WatchingLoad,peerReport?.Observe==true?loadReader.Read():null),pendingOrder,
        computerPair.Primary?null:ServiceSnapshot(),phoneOrder,computerPair.Primary?null:PhoneSnapshot());

    async Task CheckComputer()
    {
        if(checkingComputer||computerLife==null)return;
        var token=computerLife.Token;
        checkingComputer=true;
        checkResult=T("Проверяем связь…","Перевіряємо зв’язок…");
        UpdateLinkBadge();refreshComputers?.Invoke();
        long before=computerFrames;
        int sent=++nextPing;long started=Environment.TickCount64;
        retryModel=retrySongs=default;
        try
        {
            for(int i=0;i<90;i++)
            {
                await Task.Delay(100,token);
                if(computerOnline&&before!=computerFrames&&(peerReport==null||peerReport.Pong==sent))
                {
                    checkResult=T("Получен ответ","Отримано відповідь")+" · "+(Environment.TickCount64-started)+" мс · "+DateTime.Now.ToString("HH:mm:ss");
                    return;
                }
            }
            checkResult=T("Нет ответа. Проверьте сеть и адрес основного ПК.","Немає відповіді. Перевірте мережу й адресу основного ПК.");
        }
        catch(OperationCanceledException){}
        finally{checkingComputer=false;UpdateLinkBadge();refreshComputers?.Invoke();}
    }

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
        computerError="";checkResult="";
        computerPair=pair;
        RefreshComputerPages();
        computerLife=new();
        serviceLife=CancellationTokenSource.CreateLinkedTokenSource(computerLife.Token);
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
            }){
                LoopbackOnly=ComputerLoopbackOnly,
                AwaitingConfirmation=value=>{awaitingConfirmation=value;RefreshComputerPages();},
                Prompt=value=>{computerPrompt=value;RefreshComputerPages();},
                ShowCode=value=>{shortCode=value;RefreshComputerPages();}
            };
            await link.Run(BeginServices,OfferServices,
                ReceiveServices,EndServices,online=>{computerOnline=online;UpdateLinkBadge();refreshComputers?.Invoke();},token);
        }
        catch(Exception)when(token.IsCancellationRequested){}
        catch(Exception e)
        {
            bool quick=computerPair is {Saved:false,Primary:false,Address.Key:""};
            if(computerPair?.Saved!=true)computerPair=null;
            computerError=quick?T("Подключение прервано. Повторите поиск или используйте ручное подключение.","Підключення перервано. Повторіть пошук або скористайтеся ручним підключенням."):
                e is TimeoutException?T("Время подключения истекло. Разрешите подключение снова.","Час підключення минув. Дозвольте підключення знову."):
                T("Нет связи. Проверьте адрес, код и доступ в локальной сети.","Немає зв’язку. Перевірте адресу, код і доступ у локальній мережі.");
            RefreshComputerPages();
        }
        finally{shortCode="";computerPrompt=null;}
    }
    async Task BeginServices(IPAddress ip,CancellationToken token)
    {
        computerModelStatus="";computerModelFailed=false;checkResult="";
        modelWatch=CancellationTokenSource.CreateLinkedTokenSource(token);
        if(computerPair!.Primary)
        {
            ComparisonHost Listen(int port)=>new(ip,port,[],Path.Combine(store.DirectoryPath,"comparison-cache"));
            int port=state.ComparisonPort==ComputerDiscovery.Port?0:state.ComparisonPort;
            ComparisonHost host;
            try{host=await Task.Run(()=>Listen(port),token);}
            catch(System.Net.Sockets.SocketException)when(port!=0){host=await Task.Run(()=>Listen(0),token);}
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
        computerFrames++;lastFrame=Environment.TickCount64;
        if(peerReport?.Ping!=frame.Report?.Ping)retryModel=default;
        peerReport=frame.Report;replyPing=frame.Report?.Ping??0;
        ReceiveControl(frame);ReceivePhone(frame);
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
            if(computerPair.Model&&frame.Model!=null&&DateTime.UtcNow>=retryModel&&AssistantIdle&&modelProbe.IsCompleted)
            {
                retryModel=DateTime.UtcNow.AddSeconds(15);
                modelProbe=ProbeComputerModel(frame,modelWatch!.Token);
            }
        }
        UpdateLinkBadge();refreshComputers?.Invoke();
    }
    async Task ProbeComputerModel(ComputerFrame frame,CancellationToken token)
    {
        // The status check must not stall live captions or the keep-alive on a slow model host.
        try
        {
            using var probe=CancellationTokenSource.CreateLinkedTokenSource(token);
            probe.CancelAfter(4500);
            var model=await ModelRelay.Probe(frame.Model!,probe.Token);
            bool share=computerPair!.Journal&&frame.Journal&&model.Shared;
            var page=share&&sharedPair==null?await ModelRelay.Sync(frame.Model!,new("read"),probe.Token):null;
            token.ThrowIfCancellationRequested();
            if(!AssistantIdle){retryModel=default;return;}
            bool changed=WaitingForModel||page!=null;
            assistantPair=frame.Model;
            if(page!=null){sharedPair=frame.Model;LoadConversation(page);}
            computerModelStatus=model.Model;computerModelFailed=false;
            if(changed){RefreshComputerPages(false);RefreshAssistant();}
        }
        catch(Exception)when(token.IsCancellationRequested){}
        catch(Exception)
        {
            computerModelFailed=true;
            computerModelStatus=T("Проверьте Ollama на втором ПК","Перевірте Ollama на другому ПК");
            retryModel=DateTime.UtcNow.AddSeconds(7);
        }
        UpdateLinkBadge();refreshComputers?.Invoke();
    }
    bool AssistantIdle=>assistantWork==null&&conversations.Count==0&&pendingJournal.IsCompleted;
    async Task EndServices()
    {
        ClearPhoneLink();peerReport=null;lastFrame=0;replyPing=0;checkResult="";
        computerCaption=null;speechRevision=-1;
        modelWatch?.Cancel();
        await ClearServiceControl(false);
        await modelProbe;modelWatch?.Dispose();modelWatch=null;
        computerModelFailed=false;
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
        await ClearServiceControl(true);
        shortCode="";computerPrompt=null;
        if(localSpeechPipe!=null)
        {
            try{await localSpeechPipe;}catch(Exception){}
            localSpeechPipe=null;await StopSpeech();
        }
        computerLife=null;life.Dispose();
    }
}
