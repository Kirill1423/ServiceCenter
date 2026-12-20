// SPDX-License-Identifier: GPL-3.0-only
using System.Diagnostics;
using System.IO;
using System.Text;
using System.Text.Json;
using ServiceCenter.Computers;
using ServiceCenter.Components;

namespace ServiceCenter;

public sealed partial class MainWindow
{
    ServiceOrder? pendingOrder;
    ServiceView? peerServices;
    long nextOrder,receivedOrder;
    ServiceIssue serviceIssue;
    bool loadingModel,loadedModel,changingSpeech,managedSpeech,startedRemotely;
    Task modelChange=Task.CompletedTask,speechChange=Task.CompletedTask;
    CancellationTokenSource? serviceLife;
    DateTime nextMemoryCheck;
    int memoryRevision;
    internal Func<bool,CancellationToken,Task>? TestSpeechControl {get;init;}
    ServiceView ServiceSnapshot()=>new(receivedOrder,serviceIssue,loadingModel,loadedModel,changingSpeech,managedSpeech,
        computerPair?.RemoteMic==true,!string.IsNullOrWhiteSpace(state.CaptionInput),computerPair?.Captions==true,computerPair?.Model==true,CatalogSnapshot());

    void ServiceButton(ServiceAction action)
    {
        if(closingWindow||computerPair is not {Saved:true} pair)return;
        if(pair.Primary)
        {
            if(!computerOnline||peerServices==null||pendingOrder!=null)return;
            pendingOrder=new(++nextOrder,action);
            renderPeerCatalog?.Invoke();
        }
        else ExecuteService(action,false);
        refreshComputers?.Invoke();
    }
    void ReceiveControl(ComputerFrame frame)
    {
        if(computerPair!.Primary)
        {
            peerServices=frame.View;
            if(pendingOrder!=null&&peerServices?.Received==pendingOrder.Number)
            {
                pendingOrder=null;
                retryModel=default;
            }
            renderPeerCatalog?.Invoke();
            return;
        }
        if(frame.Order is {} cmd&&cmd.Number>receivedOrder)
        {
            receivedOrder=cmd.Number;
            ExecuteService(cmd.Action,true);
        }
        if(!loadingModel&&DateTime.UtcNow>=nextMemoryCheck&&computerPair.Model&&serviceLife!=null)
        {
            nextMemoryCheck=DateTime.UtcNow.AddSeconds(12);
            _=ReadMemory(memoryRevision,serviceLife.Token);
        }
    }
    async Task ReadMemory(int revision,CancellationToken token)
    {
        using var timeout=CancellationTokenSource.CreateLinkedTokenSource(token);
        timeout.CancelAfter(3000);
        bool active=false;
        try{active=(await TrialModel(state.AssistantModel).Memory(timeout.Token)).Size!=null;}
        catch(Exception){}
        if(!token.IsCancellationRequested&&revision==memoryRevision)loadedModel=active;
    }
    void ExecuteService(ServiceAction action,bool remote)
    {
        if(computerPair is not {Saved:true,Primary:false} pair||serviceLife==null||serviceLife.IsCancellationRequested||closingWindow)return;
        serviceIssue=ServiceIssue.None;
        var token=remote?modelWatch!.Token:serviceLife.Token;
        switch(action)
        {
            case ServiceAction.LoadModel:
            case ServiceAction.UnloadModel:
                if(!pair.Model||remote&&peerReport?.Model!=true){serviceIssue=ServiceIssue.Permission;return;}
                if(loadingModel||!AssistantIdle||componentJob!=null||modelJob!=null){serviceIssue=ServiceIssue.Busy;return;}
                modelChange=ChangeModel(action==ServiceAction.LoadModel,token);
                break;
            case ServiceAction.StartSpeech:
            case ServiceAction.StopSpeech:
                bool start=action==ServiceAction.StartSpeech;
                if(!pair.Captions||remote&&start&&!pair.RemoteMic){serviceIssue=ServiceIssue.Permission;return;}
                if(changingSpeech){serviceIssue=ServiceIssue.Busy;return;}
                if(managedSpeech==start)return;
                if(start)
                {
                    if(componentJob!=null){serviceIssue=ServiceIssue.Busy;return;}
                    if(string.IsNullOrWhiteSpace(state.CaptionInput)){serviceIssue=ServiceIssue.MissingDevice;return;}
                    if(Running(recognizerProcess)||speechReceiver?.Buffer.Snapshot().State is "connected" or "paused")
                    {serviceIssue=ServiceIssue.SeparateWindow;return;}
                }
                startedRemotely=start&&remote;
                speechChange=ChangeSpeech(start,token);
                break;
            default:
                if(remote)RemoteComponent(action);
                break;
        }
    }
    async Task ChangeModel(bool load,CancellationToken token)
    {
        loadingModel=true;memoryRevision++;
        try
        {
            if(load)await LaunchEngine(token);
            token.ThrowIfCancellationRequested();
            await TrialModel(state.AssistantModel).SetLoaded(load,token);
            loadedModel=load;
            nextMemoryCheck=DateTime.UtcNow.AddSeconds(12);
        }
        catch(Exception){serviceIssue=ServiceIssue.Model;}
        finally{loadingModel=false;refreshComputers?.Invoke();}
    }
    async Task ChangeSpeech(bool start,CancellationToken token)
    {
        changingSpeech=true;
        try
        {
            if(TestSpeechControl!=null)await TestSpeechControl(start,token);
            else if(start)await BeginManagedSpeech(token);
            else await EndManagedSpeech();
            managedSpeech=start;
        }
        catch(Exception e)
        {
            await EndManagedSpeech();
            managedSpeech=false;
            serviceIssue=e is FileNotFoundException?ServiceIssue.MissingPackage:ServiceIssue.Speech;
        }
        finally
        {
            changingSpeech=false;
            if(!managedSpeech)startedRemotely=false;
            refreshComputers?.Invoke();
        }
    }
    Process? speechWorker;
    async Task BeginManagedSpeech(CancellationToken token)
    {
        var files=Packages;
        var module=ComponentPackage.Speech;
        string exe=files.Entry(module);
        var model=state.CaptionModel switch{"base"=>ComponentPackage.Base,"small"=>ComponentPackage.Small,_=>null};
        string path=model==null?Path.Combine(Path.GetDirectoryName(exe)!,"models","ggml-tiny.bin"):files.Entry(model);
        if(files.Version(module)!=module.Version||!File.Exists(exe)||!File.Exists(path))throw new FileNotFoundException();
        var pairing=speechReceiver?.Pairing.Encode()??throw new InvalidOperationException();
        var info=new ProcessStartInfo(exe){
            WorkingDirectory=Path.GetDirectoryName(exe)!,UseShellExecute=false,CreateNoWindow=true,
            RedirectStandardInput=true,RedirectStandardOutput=true,StandardInputEncoding=new UTF8Encoding(false),
            ArgumentList={"--managed"}};
        var worker=speechWorker=Process.Start(info)??throw new IOException();
        await worker.StandardInput.WriteLineAsync(JsonSerializer.Serialize(new{Pairing=pairing,Model=path,Device=state.CaptionInput,Channel=state.CaptionChannel}));
        using var limit=CancellationTokenSource.CreateLinkedTokenSource(token);
        limit.CancelAfter(TimeSpan.FromSeconds(55));
        if(await worker.StandardOutput.ReadLineAsync(limit.Token)!="ready")throw new IOException();
        token.ThrowIfCancellationRequested();
        _=ObserveWorker(worker);
    }
    async Task ObserveWorker(Process worker)
    {
        try{await worker.WaitForExitAsync();}
        catch(InvalidOperationException){return;}
        if(speechWorker!=worker)return;
        speechWorker=null;worker.Dispose();managedSpeech=startedRemotely=false;
        serviceIssue=ServiceIssue.Speech;refreshComputers?.Invoke();
    }
    async Task EndManagedSpeech()
    {
        var worker=speechWorker;speechWorker=null;
        if(worker==null)return;
        try
        {
            try{worker.StandardInput.Close();}catch(IOException){}
            try{await worker.WaitForExitAsync().WaitAsync(TimeSpan.FromSeconds(4));}
            catch(TimeoutException){if(!worker.HasExited)worker.Kill();await worker.WaitForExitAsync();}
        }
        catch(InvalidOperationException){}
        finally{worker.Dispose();}
    }
    async Task ClearServiceControl(bool all)
    {
        pendingOrder=null;peerServices=null;receivedOrder=0;
        renderPeerCatalog?.Invoke();
        if(all)serviceLife?.Cancel();
        if(all||startedRemotely)
        {
            await speechChange;
            if(managedSpeech)await ChangeSpeech(false,CancellationToken.None);
        }
        if(all)
        {
            await modelChange;
            serviceLife?.Dispose();serviceLife=null;
            serviceIssue=ServiceIssue.None;loadedModel=false;
        }
    }
}
