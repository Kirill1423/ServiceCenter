// SPDX-License-Identifier: GPL-3.0-only
using System.Diagnostics;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Net.Http.Json;
using System.Text.Json;
using ServiceCenter.Assistant;
using ServiceCenter.Components;
using ServiceCenter.Speech;
using ServiceCenter.Updates;

namespace ServiceCenter.Components
{
    internal sealed record ModelInventory(string Version,Dictionary<string,long> Models)
    {
        internal static readonly ModelInventory Offline=new("",new());
        internal bool Online=>Version.Length>0;
    }

    internal sealed class LocalEngine(HttpClient? test=null)
    {
        static readonly HttpClient network=new(new HttpClientHandler{AllowAutoRedirect=false,UseCookies=false,UseProxy=false})
            {BaseAddress=new("http://127.0.0.1:11434/"),MaxResponseContentBufferSize=2_000_000,Timeout=TimeSpan.FromSeconds(12)};
        internal async Task<ModelInventory> Detect(CancellationToken ct)
        {
            using var probe=CancellationTokenSource.CreateLinkedTokenSource(ct);
            probe.CancelAfter(3500);
            try
            {
                var http=test??network;
                var info=await http.GetFromJsonAsync<JsonElement>("api/version",probe.Token);
                var page=await http.GetFromJsonAsync<JsonElement>("api/tags",probe.Token);
                var models=new Dictionary<string,long>(StringComparer.OrdinalIgnoreCase);
                foreach(var row in page.GetProperty("models").EnumerateArray())
                    if(row.GetProperty("name").GetString() is {} name)models[name]=row.GetProperty("size").GetInt64();
                return new(info.GetProperty("version").GetString()??"",models);
            }
            catch(Exception e)when(!ct.IsCancellationRequested&&e is HttpRequestException or OperationCanceledException or JsonException or InvalidOperationException or KeyNotFoundException or FormatException)
            {return ModelInventory.Offline;}
        }
        internal async Task Remove(string name,CancellationToken ct)
        {
            if(!LocalModel.Candidate(name)&&name!=LocalModel.Legacy)throw new ArgumentException(nameof(name));
            using var request=new HttpRequestMessage(HttpMethod.Delete,"api/delete"){Content=JsonContent.Create(new{model=name})};
            using var response=await (test??network).SendAsync(request,ct);
            response.EnsureSuccessStatusCode();
        }
    }
}

namespace ServiceCenter
{
    public sealed partial class MainWindow
    {
        internal LocalEngine ComponentEngine {get;set;}=new();
        ComponentFiles Packages=>new(Path.Combine(string.IsNullOrWhiteSpace(state.ComponentParent)?store.DirectoryPath:state.ComponentParent,"ServiceCenter.Components"));
        ModelInventory inventory=ModelInventory.Offline;
        CancellationTokenSource? componentJob,localPipeLife;
        Task componentWork=Task.CompletedTask,localPipeTask=Task.CompletedTask;
        Process? localEngineProcess,recognizerProcess;
        string componentNote="",componentOperation="";
        TransferStatus? componentProgress;
        Action? renderComponents,renderTransfer;
        static string ExistingEngine=>Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"Programs","Ollama","ollama.exe");
        static bool Running(Process? process)=>process is {HasExited:false};
        async Task StopLocalPipe()
        {
            if(localPipeLife==null)return;
            var previous=localPipeLife;localPipeLife=null;previous.Cancel();
            try{await localPipeTask;}catch(Exception){}
            previous.Dispose();
        }
        async Task StopComponentWork()
        {
            componentJob?.Cancel();
            try{await componentWork;}
            finally
            {
                var engine=localEngineProcess;
                var recognizer=recognizerProcess;
                localEngineProcess=recognizerProcess=null;
                await Task.WhenAll(StopOwnedProcess(engine,false),StopOwnedProcess(recognizer,true));
            }
        }

        // Only process handles obtained from our own launches, never service names or network peers.
        internal static async Task StopOwnedProcess(Process? process,bool graceful)
        {
            if(process==null)return;
            using(process)
            {
                try
                {
                    if(!Running(process))return;
                    if(graceful&&process.CloseMainWindow())
                    {
                        try{await process.WaitForExitAsync().WaitAsync(TimeSpan.FromMilliseconds(1500));}
                        catch(TimeoutException){}
                    }
                    if(!Running(process))return;
                    process.Kill(entireProcessTree:true);
                    await process.WaitForExitAsync().WaitAsync(TimeSpan.FromSeconds(3));
                }
                catch(InvalidOperationException)when(!Running(process)){}
            }
        }
        async Task LaunchEngine(CancellationToken token)
        {
            inventory=await ComponentEngine.Detect(token);
            if(inventory.Online)return;
            bool external=File.Exists(ExistingEngine);
            var packages=Packages;
            if(!external&&packages.Version(ComponentPackage.Engine)==null)throw new FileNotFoundException();
            if(!Running(localEngineProcess))
            {
                var settings=new ProcessStartInfo(external?ExistingEngine:packages.Entry(ComponentPackage.Engine)){
                    UseShellExecute=false,CreateNoWindow=true,WindowStyle=ProcessWindowStyle.Hidden};
                settings.ArgumentList.Add("serve");
                settings.Environment["OLLAMA_HOST"]="127.0.0.1:11434";
                if(!external)settings.Environment["OLLAMA_MODELS"]=Path.Combine(packages.Root,"models");
                localEngineProcess?.Dispose();
                localEngineProcess=Process.Start(settings);
            }
            for(int i=0;i<15;i++)
            {
                await Task.Delay(500,token);
                inventory=await ComponentEngine.Detect(token);
                if(inventory.Online)return;
                if(!Running(localEngineProcess))break;
            }
            throw new IOException("Ollama");
        }
        async Task LaunchSpeech(ComponentPackage? model,CancellationToken token)
        {
            var files=Packages;
            if(files.Version(ComponentPackage.Speech)==null)throw new FileNotFoundException();
            if(managedSpeech||changingSpeech||Running(recognizerProcess))throw new InvalidOperationException(T("Закройте окно распознавания перед сменой модели.","Закрийте вікно розпізнавання перед зміною моделі."));
            if(ComputerMode)
            {
                if(computerPair is not {Primary:false,Captions:true}||speechReceiver==null||localSpeechPipe?.IsCompleted!=false)
                    throw new InvalidOperationException(T("Включите передачу субтитров в разделе «Компьютеры» на втором ПК.","Увімкніть передавання субтитрів у розділі «Комп’ютери» на другому ПК."));
            }
            else
            {
                if(speechStarting||speechReceiver!=null&&localPipeLife==null)
                    throw new InvalidOperationException(T("Сначала остановите отдельный приём субтитров.","Спершу зупиніть окреме приймання субтитрів."));
                if(speechReceiver==null)
                {
                    speechStarting=true;
                    try
                    {
                        var receiver=await Task.Run(()=>new SpeechReceiver(IPAddress.Loopback,0),token);
                        if(token.IsCancellationRequested){await receiver.DisposeAsync();token.ThrowIfCancellationRequested();}
                        speechReceiver=receiver;speechRevision=-1;
                        localPipeLife=new();
                        localPipeTask=LocalSpeechLink.Serve(receiver.Pairing,localPipeLife.Token);
                        if(localPipeTask.IsCompleted){await StopSpeech();throw new IOException();}
                        settingsForms.Remove("speech");RefreshSpeech();
                    }
                    finally{speechStarting=false;}
                }
            }
            var exe=files.Entry(ComponentPackage.Speech);
            string file=model==null?Path.Combine(Path.GetDirectoryName(exe)!,"models","ggml-tiny.bin"):files.Entry(model);
            if(!File.Exists(file)||!File.Exists(exe))
            {
                if(localPipeLife!=null)await StopSpeech();
                throw new FileNotFoundException();
            }
            var start=new ProcessStartInfo(exe){UseShellExecute=false,WorkingDirectory=Path.GetDirectoryName(exe)!};
            start.ArgumentList.Add("--model");start.ArgumentList.Add(file);
            recognizerProcess?.Dispose();
            try{recognizerProcess=Process.Start(start)??throw new IOException();}
            catch{recognizerProcess=null;if(localPipeLife!=null)await StopSpeech();throw;}
            if(localPipeLife!=null)
            {
                var process=recognizerProcess;var pipe=localPipeLife;
                _=Watch();
                async Task Watch()
                {
                    try
                    {
                        await process.WaitForExitAsync(pipe.Token);
                        if(!closingWindow&&localPipeLife==pipe&&process==recognizerProcess)await StopSpeech();
                    }
                    catch(Exception e)when(e is OperationCanceledException or InvalidOperationException){}
                }
            }
        }
        void RunComponent(string title,Func<CancellationToken,Task> action,bool readOnly=false)
        {
            if(componentJob!=null||closingWindow)return;
            if(!readOnly&&(loadingModel||changingSpeech||ServiceRunning||fetchingSetup||modelJob!=null||!AssistantIdle))
            {
                componentNote=T("Завершите служение, обновление или запрос Джарвиса.","Завершіть служіння, оновлення або запит Джарвіса.");
                renderTransfer?.Invoke();return;
            }
            var job=componentJob=new();
            componentOperation=title;componentNote="";componentProgress=null;
            if(!readOnly&&settingsCategory=="components")workScroll.ScrollToTop();
            renderComponents?.Invoke();
            componentWork=Work();
            async Task Work()
            {
                bool succeeded=false;
                try
                {
                    await action(job.Token);
                    succeeded=true;
                    if(!readOnly)componentNote=title+T(" · готово"," · готово");
                }
                catch(OperationCanceledException)when(job.IsCancellationRequested)
                {componentNote=T("Операция отменена.","Операцію скасовано.");}
                catch(Exception e)
                {
                    componentNote=e switch
                    {
                        InvalidDataException=>T("Файл не прошёл проверку. Повторите загрузку.","Файл не пройшов перевірку. Повторіть завантаження."),
                        HttpRequestException or OperationCanceledException=>T("Нет ответа. Проверьте сеть и повторите попытку.","Немає відповіді. Перевірте мережу й повторіть спробу."),
                        UnauthorizedAccessException=>T("Нет доступа к папке.","Немає доступу до папки."),
                        _=>title+" · "+e.Message
                    };
                }
                finally
                {
                    FinishCatalogJob(job,succeeded);
                    componentJob=null;componentProgress=null;job.Dispose();
                    if(!closingWindow)renderComponents?.Invoke();
                }
            }
        }
        void InstallComponent(ComponentPackage package,string title)
        {
            RunComponent(title,async ct=>{
                var files=Packages;
                var progress=new Progress<TransferStatus>(report=>{
                    if(componentJob?.Token!=ct||closingWindow)return;
                    componentProgress=report;renderTransfer?.Invoke();
                });
                await Task.Run(()=>files.Install(package,progress,ct),ct);
            });
        }
        void PullComponent(string name)
        {
            RunComponent(name,async ct=>{
                var timer=Stopwatch.StartNew();
                long start=-1;
                await TrialModel(name).Download(_=>{},ct,(done,total)=>{
                    if(start<0||done<start){start=done;timer.Restart();}
                    componentProgress=new(done,total,(done-start)/Math.Max(.01,timer.Elapsed.TotalSeconds));
                    renderTransfer?.Invoke();
                });
                inventory=await ComponentEngine.Detect(ct);
            });
        }
    }
}
