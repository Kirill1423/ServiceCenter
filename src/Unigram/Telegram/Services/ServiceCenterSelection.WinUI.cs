// ServiceCenter integration, 2026-12-01. SPDX-License-Identifier: GPL-3.0-only
#if WINUI3
#nullable enable
using System;
using System.IO;
using System.IO.Pipes;
using System.Threading;
using System.Threading.Tasks;
using ServiceCenter.Telegram.Unigram;

namespace Telegram.Services;

public static class ServiceCenterSelection
{
    public static bool Enabled=>GetPipe()!=null;
    static string? GetPipe()
    {
        string? name=Environment.GetEnvironmentVariable("SERVICECENTER_UNIGRAM_PIPE");
        return name!=null&&name.StartsWith("ServiceCenter.Unigram.",StringComparison.Ordinal)&&name.Length<=128&&Array.TrueForAll(name.ToCharArray(),c=>char.IsAsciiLetterOrDigit(c)||c=='.'||c=='-')?name:null;
    }
    // Called only by the user's context-menu command, never on selecting/reading a message.
    public static async Task PublishAsync(long chatId,long messageId,string originalText)
    {
        await SendAsync(BridgeProtocol.Create("findSongs",Guid.NewGuid(),new SelectedSongMessage(chatId,messageId,originalText))).ConfigureAwait(false);
    }
    public static Task AttachWindowAsync(long handle)=>SendAsync(BridgeProtocol.Create("hello",Guid.NewGuid(),new ClientHello(Environment.ProcessId,handle)));
    public static Task PresentAsync(SelectedPresentation presentation)=>SendAsync(BridgeProtocol.Create("presentation",Guid.NewGuid(),presentation));
    public static Task MaterialAsync(SelectedMaterial item)=>SendAsync(BridgeProtocol.Create("material",Guid.NewGuid(),item));
    public static Task VideoAsync(SelectedVideo video)=>SendAsync(BridgeProtocol.Create("video",Guid.NewGuid(),video));
    static readonly SemaphoreSlim NoticeGate = new(1,1);
    internal static async Task NotifyAsync(ChatNotice notice)
    {
        // Preserve add/remove order. A disconnected host must never cause a Windows toast.
        await NoticeGate.WaitAsync().ConfigureAwait(false);
        try { await SendAsync(BridgeProtocol.Create("chatNotice", Guid.NewGuid(), notice)).ConfigureAwait(false); }
        catch (Exception) { /* A transient alert can expire while the owner closes. */ }
        finally { NoticeGate.Release(); }
    }
    static async Task SendAsync(BridgePacket request)
    {
        string name=GetPipe()??throw new InvalidOperationException("Центр служения не подключён.");
        using var cancellation=new CancellationTokenSource(TimeSpan.FromSeconds(10));
        using var pipe=new NamedPipeClientStream(".",name,PipeDirection.InOut,PipeOptions.Asynchronous);
        await pipe.ConnectAsync(cancellation.Token).ConfigureAwait(false);
        using var reader=new StreamReader(pipe);using var writer=new StreamWriter(pipe);
        await BridgeProtocol.Write(writer,request,cancellation.Token).ConfigureAwait(false);
        var reply=await BridgeProtocol.Read(reader,cancellation.Token).ConfigureAwait(false);
        if(reply==null||reply.Kind!="reply"||reply.RequestId!=request.RequestId)throw new IOException("Программа не подтвердила получение списка.");
        var result=BridgeProtocol.Payload<BridgeReply>(reply);
        if(!result.Success)throw new IOException(result.Error??"Не удалось передать список песен.");
    }
}
#endif
