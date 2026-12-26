using System.Diagnostics;
using System.IO;
using System.IO.Pipes;
using System.Text.Json;

namespace ServiceCenter;
public sealed class OutputController:IDisposable
{
    readonly string name;readonly CancellationTokenSource cancellation=new();readonly object gate=new();
    readonly SemaphoreSlim changed=new(0,1);
    void Wake(){if(changed.CurrentCount==0)try{changed.Release();}catch(SemaphoreFullException){}}
    internal const int HoldMilliseconds=5000;
    public Func<int>? FadeTime {get;init;}
    OutputMessage desired=new("background",0);long sequence,uiAlive=Environment.TickCount64;
    bool interrupted;
    internal bool Connecting=>connectionTask is {IsCompleted:false}&&!Connected;
    Task? connectionTask,shutdownTask;Process? ownedProcess;NamedPipeClientStream? activePipe;bool stopping,closeDelivered;
    public bool Connected {get;private set;}
    public string PipeName=>name;
    public bool Live {get;private set;}
    internal long FrameRevision {get{lock(gate)return sequence;}}
    public int LiveSlide {get;private set;}
    public int LiveTotal {get;private set;}
    public OutputController(string data){name="ServiceCenter.Output."+Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(data)))[..20];}
    public void Touch(){lock(gate){ExpireFrame();uiAlive=Environment.TickCount64;}}
    internal bool TakeInterruption(){lock(gate){bool value=interrupted;interrupted=false;return value;}}
    void ExpireFrame()
    {
        if(Environment.TickCount64-uiAlive<HoldMilliseconds||desired.Kind!="live")return;
        desired=desired with{Kind="background",Sequence=++sequence,Frame=null};
        Live=false;interrupted=true;Wake();
    }
    public void Start(DisplayInfo display,string color,string? background)
    {
        lock(gate){if(stopping)return;desired=new("background",++sequence,color,background,Display:display);Live=false;if(connectionTask==null||connectionTask.IsCompleted)connectionTask=RunAsync();}
    }
    async Task RunAsync()
    {
        try
        {
            var client=new NamedPipeClientStream(".",name,PipeDirection.Out,PipeOptions.Asynchronous);activePipe=client;
            try{await client.ConnectAsync(300,cancellation.Token);}
            catch(TimeoutException)
            {
                client.Dispose();lock(gate){if(stopping)return;var info=new ProcessStartInfo(Environment.ProcessPath!){UseShellExecute=false,CreateNoWindow=true};info.ArgumentList.Add("--output");info.ArgumentList.Add(name);ownedProcess=Process.Start(info);}
                client=new NamedPipeClientStream(".",name,PipeDirection.Out,PipeOptions.Asynchronous);activePipe=client;await client.ConnectAsync(8000,cancellation.Token);
            }
            using(client)using(var writer=new StreamWriter(client){AutoFlush=true})
            {
                Connected=true;long sent=-1;
                while(!cancellation.IsCancellationRequested)
                {
                    OutputMessage message;
                    lock(gate)
                    {
                        ExpireFrame();message=desired;
                    }
                    var packet=message.Sequence!=sent?message:new OutputMessage("heartbeat",sent);
                    await writer.WriteLineAsync(JsonSerializer.Serialize(packet).AsMemory(),cancellation.Token);sent=message.Sequence;
                    if(message.Kind=="close"){closeDelivered=true;break;}
                    await changed.WaitAsync(400,cancellation.Token);
                }
            }
        }
        catch(Exception e)when(e is IOException or OperationCanceledException or TimeoutException or ObjectDisposedException or System.ComponentModel.Win32Exception){}
        finally{Connected=false;Live=false;activePipe?.Dispose();activePipe=null;}
    }
    // Changing the standby background must never replace a live frame with the operator's preview.
    public void SetBackground(string color,string? background)
    {
        lock(gate)
        {
            if(stopping)return;
            desired=desired with{Color=color,Background=background,Sequence=++sequence};Wake();
        }
    }
    public void Configure(DisplayInfo? display,string color,string? background){lock(gate){if(stopping)return;desired=new("background",++sequence,color,background,Display:display);Live=false;Wake();}}
    public void Send(byte[] png,int slide,int total){lock(gate){if(stopping)return;uiAlive=Environment.TickCount64;desired=desired with{Kind="live",Sequence=++sequence,Frame=Convert.ToBase64String(png),Slide=slide,Total=total,FadeMs=FadeTime?.Invoke()??0};Live=true;LiveSlide=slide;LiveTotal=total;Wake();}}
    internal byte[]? LivePng()
    {
        lock(gate)return Connected&&Live&&desired is {Kind:"live",Frame:{} png}?Convert.FromBase64String(png):null;
    }
    public void Clear(){lock(gate){if(stopping)return;desired=desired with{Kind="background",Sequence=++sequence,Frame=null};Live=false;Wake();}}
    public Task ShutdownAsync()
    {
        lock(gate){if(shutdownTask!=null)return shutdownTask;stopping=true;Live=false;desired=desired with{Kind="close",Sequence=++sequence,Frame=null};Wake();return shutdownTask=ShutdownCoreAsync();}
    }
    async Task ShutdownCoreAsync()
    {
        try
        {
            if(connectionTask!=null){try{await connectionTask.WaitAsync(TimeSpan.FromSeconds(2));}catch(TimeoutException){}}
            cancellation.Cancel();activePipe?.Dispose();
            if(!closeDelivered)
            {
                // Also close a host left on this data channel by a previous application run.
                using var timeout=new CancellationTokenSource(TimeSpan.FromSeconds(1));
                try
                {
                    using var client=new NamedPipeClientStream(".",name,PipeDirection.Out,PipeOptions.Asynchronous);await client.ConnectAsync(500,timeout.Token);
                    using var writer=new StreamWriter(client){AutoFlush=true};await writer.WriteLineAsync(JsonSerializer.Serialize(new OutputMessage("close",long.MaxValue)).AsMemory(),timeout.Token);await writer.FlushAsync(timeout.Token);closeDelivered=true;
                }
                catch(Exception e)when(e is IOException or TimeoutException or OperationCanceledException){}
            }
            if(ownedProcess!=null)
            {
                using var timeout=new CancellationTokenSource(TimeSpan.FromSeconds(2));
                try{await ownedProcess.WaitForExitAsync(timeout.Token);}catch(OperationCanceledException){try{if(!ownedProcess.HasExited)ownedProcess.Kill();}catch(InvalidOperationException){}}
            }
        }
        finally{Connected=false;Live=false;}
    }
    public void Dispose()=>_=ShutdownAsync();
}
