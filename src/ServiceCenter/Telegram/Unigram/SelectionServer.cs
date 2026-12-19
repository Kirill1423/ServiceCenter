// SPDX-License-Identifier: GPL-3.0-only
using System.IO;
using System.IO.Pipes;
using System.Runtime.InteropServices;

namespace ServiceCenter.Telegram.Unigram;

// One short connection per explicit context-menu action. No clipboard polling.
public sealed class SelectionServer(int clientProcessId,Func<SelectedSongMessage,CancellationToken,Task> selected,Func<ClientHello,CancellationToken,Task>? windowReady=null,string? name=null)
{
    public Action<ChatNotice>? Notice {get;init;}
    public Action<SelectedPresentation>? Presentation {get;init;}
    public Action<SelectedMaterial>? Material {get;init;}
    public Action<SelectedVideo>? Video {get;init;}
    [DllImport("kernel32.dll",SetLastError=true)]static extern bool GetNamedPipeClientProcessId(Microsoft.Win32.SafeHandles.SafePipeHandle pipe,out uint processId);
    public string PipeName{get;}=name??("ServiceCenter.Unigram."+Environment.ProcessId+"."+Guid.NewGuid().ToString("N"));
    public async Task Run(CancellationToken cancellation)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(clientProcessId);
        while(!cancellation.IsCancellationRequested)
        {
            await using var pipe=new NamedPipeServerStream(PipeName,PipeDirection.InOut,1,PipeTransmissionMode.Byte,PipeOptions.Asynchronous|PipeOptions.CurrentUserOnly);
            try
            {
                await pipe.WaitForConnectionAsync(cancellation).ConfigureAwait(false);
                if(!GetNamedPipeClientProcessId(pipe.SafePipeHandle,out uint processId)||processId!=clientProcessId)continue;
                using var deadline=CancellationTokenSource.CreateLinkedTokenSource(cancellation);deadline.CancelAfter(TimeSpan.FromSeconds(10));
                using var reader=new StreamReader(pipe);using var writer=new StreamWriter(pipe);
                var packet=await BridgeProtocol.Read(reader,deadline.Token).ConfigureAwait(false);
                if(packet?.Kind is not ("findSongs" or "hello" or "chatNotice" or "presentation" or "video" or "material"))continue;
                BridgeReply reply;
                try
                {
                    if(packet.Kind=="chatNotice")Notice?.Invoke(BridgeProtocol.Payload<ChatNotice>(packet));
                    else if(packet.Kind=="material")(Material??throw new InvalidOperationException()).Invoke(BridgeProtocol.Payload<SelectedMaterial>(packet));
                    else if(packet.Kind=="video")(Video??throw new InvalidOperationException()).Invoke(BridgeProtocol.Payload<SelectedVideo>(packet));
                    else if(packet.Kind=="presentation")
                    {
                        if(Presentation==null)throw new InvalidOperationException();
                        Presentation(BridgeProtocol.Payload<SelectedPresentation>(packet));
                    }
                    else if(packet.Kind=="hello")
                    {
                        var hello=BridgeProtocol.Payload<ClientHello>(packet);
                        if(hello.ProcessId!=clientProcessId||windowReady==null)throw new InvalidDataException();
                        await windowReady(hello,deadline.Token).ConfigureAwait(false);
                    }
                    else await selected(BridgeProtocol.Payload<SelectedSongMessage>(packet),deadline.Token).ConfigureAwait(false);
                    reply=new(true,null);
                }
                catch(OperationCanceledException){throw;}
                catch(Exception){reply=new(false,"Не удалось подготовить поиск песен.");}
                await BridgeProtocol.Write(writer,BridgeProtocol.Create("reply",packet.RequestId,reply),deadline.Token).ConfigureAwait(false);
            }
            catch(OperationCanceledException)when(cancellation.IsCancellationRequested){break;}
            catch(Exception ex)when(ex is IOException or System.Text.Json.JsonException or OperationCanceledException){/* Bad/disconnected clients do not end the next connection. */}
        }
    }
}
