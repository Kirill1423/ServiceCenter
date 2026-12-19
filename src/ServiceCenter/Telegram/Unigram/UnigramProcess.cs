// SPDX-License-Identifier: GPL-3.0-only
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;

namespace ServiceCenter.Telegram.Unigram;

public sealed class UnigramProcess: IAsyncDisposable
{
    [DllImport("user32.dll")]static extern uint GetWindowThreadProcessId(IntPtr window,out uint process);
    [DllImport("user32.dll",SetLastError=true)]static extern bool PostMessageW(IntPtr window,uint message,IntPtr wParam,IntPtr lParam);
    readonly CancellationTokenSource lifetime=new();
    readonly TaskCompletionSource<IntPtr> ready=new(TaskCreationOptions.RunContinuationsAsynchronously);
    Process? process;Task? server;IntPtr window;bool disposed;int childId;
    public int ProcessId=>childId;
    public UnigramCommands? Commands{get;private set;}
    public bool ForcedTermination{get;private set;}
    public bool IsRunning=>!disposed&&process!=null&&!process.HasExited;
    public event Action? Exited;
    public event Action<ChatNotice>? Notice;
    public event Action<SelectedPresentation>? Presentation;
    public event Action<SelectedMaterial>? Material;
    public event Action<SelectedVideo>? Video;
    public async Task<IntPtr> Start(string executable,string dataDirectory,Func<SelectedSongMessage,CancellationToken,Task> selected,CancellationToken cancellation,IntPtr hostWindow=default)
    {
        if(process!=null||disposed)throw new InvalidOperationException("Unigram process has already been started or disposed.");
        if(!Path.IsPathFullyQualified(executable)||!File.Exists(executable)||!Path.IsPathFullyQualified(dataDirectory))throw new FileNotFoundException("Adapted Unigram executable/data directory is unavailable.");
        string pipe="ServiceCenter.Unigram."+Environment.ProcessId+"."+Guid.NewGuid().ToString("N");
        var start=new ProcessStartInfo(executable){UseShellExecute=false,WorkingDirectory=Path.GetDirectoryName(executable)!,CreateNoWindow=true};
        start.Environment["SERVICECENTER_UNIGRAM_PIPE"]=pipe;start.Environment["SERVICECENTER_UNIGRAM_DATA"]=Path.GetFullPath(dataDirectory);
        start.Environment["SERVICECENTER_UNIGRAM_PARENT"]=Environment.ProcessId.ToString(System.Globalization.CultureInfo.InvariantCulture);
        start.Environment.Remove("SERVICECENTER_UNIGRAM_HOST");
        if(hostWindow!=IntPtr.Zero)
        {
            GetWindowThreadProcessId(hostWindow,out uint hostOwner);if(hostOwner!=Environment.ProcessId)throw new InvalidDataException("Unigram container is not owned by this process.");
            start.Environment["SERVICECENTER_UNIGRAM_HOST"]=hostWindow.ToInt64().ToString(System.Globalization.CultureInfo.InvariantCulture);
        }
        string credentials=Path.Combine(Path.GetDirectoryName(Path.GetFullPath(dataDirectory))!,"telegram");
        start.Environment.Remove("SERVICECENTER_UNIGRAM_CREDENTIALS");
        if(new TelegramSecrets(credentials).ExportClientApi())start.Environment["SERVICECENTER_UNIGRAM_CREDENTIALS"]=credentials;
        process=Process.Start(start)??throw new IOException("Could not start adapted Unigram.");
        childId=process.Id;
        Commands=new UnigramCommands(pipe,process.Id);
        var receiver=new SelectionServer(process.Id,selected,(hello,token)=>
        {
            var handle=new IntPtr(hello.WindowHandle);GetWindowThreadProcessId(handle,out uint owner);
            if(owner!=process.Id)throw new InvalidDataException("Client announced an unrelated window.");
            window=handle;ready.TrySetResult(handle);return Task.CompletedTask;
        },pipe){Notice=n=>Notice?.Invoke(n),Material=m=>(Material??throw new InvalidOperationException()).Invoke(m),Video=v=>(Video??throw new InvalidOperationException()).Invoke(v),Presentation=p=>(Presentation??throw new InvalidOperationException()).Invoke(p)};
        server=receiver.Run(lifetime.Token);
        _=ObserveExit(process);
        using var timeout=CancellationTokenSource.CreateLinkedTokenSource(cancellation,lifetime.Token);timeout.CancelAfter(TimeSpan.FromSeconds(45));
        try{return await ready.Task.WaitAsync(timeout.Token).ConfigureAwait(false);}
        catch{await DisposeAsync().ConfigureAwait(false);throw;}
    }
    async Task ObserveExit(Process child)
    {
        try{await child.WaitForExitAsync(lifetime.Token).ConfigureAwait(false);ready.TrySetException(new IOException("Unigram exited before its window was ready."));Exited?.Invoke();}
        catch(OperationCanceledException){}
    }
    public async ValueTask DisposeAsync()
    {
        if(disposed)return;disposed=true;
        if(process!=null)
        {
            if(!process.HasExited)
            {
                if(window!=IntPtr.Zero)PostMessageW(window,0x0010,IntPtr.Zero,IntPtr.Zero);
                using var timeout=new CancellationTokenSource(TimeSpan.FromSeconds(10));
                try{await process.WaitForExitAsync(timeout.Token).ConfigureAwait(false);}
                catch(OperationCanceledException){if(!process.HasExited){ForcedTermination=true;process.Kill(entireProcessTree:true);await process.WaitForExitAsync().ConfigureAwait(false);}}
            }
            process.Dispose();
        }
        lifetime.Cancel();if(server!=null)await server.ConfigureAwait(false);lifetime.Dispose();
    }
}
