// ServiceCenter integration, 2026-12-02. SPDX-License-Identifier: GPL-3.0-only
#if WINUI3
#nullable enable
using System;
using System.Collections.Concurrent;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using ServiceCenter.Telegram.Unigram;

namespace Telegram.Td;

public partial class Client
{
    private sealed record HostRequest(int ClientId,TaskCompletionSource<string> Completion);
    private static readonly ConcurrentDictionary<long,HostRequest> _hostRequests=new();
    internal async Task<string> RequestServiceCenterAsync(string json,CancellationToken token)
    {
#if DEBUG
        if(_mock!=null)return await _mock.RequestServiceCenterAsync(json,token).ConfigureAwait(false);
#endif
        var completion=new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
        long id=Interlocked.Increment(ref _currentRequestId);
        _hostRequests[id]=new(_clientId,completion);
        try
        {
            SendServiceCenterBytes(id,Encoding.UTF8.GetBytes(json+"\0"));
            return await completion.Task.WaitAsync(TimeSpan.FromSeconds(85),token).ConfigureAwait(false);
        }
        finally{_hostRequests.TryRemove(id,out _);}
    }
    private unsafe void SendServiceCenterBytes(long request,byte[] bytes)
    {fixed(byte* pointer=bytes)td_send(_clientId,request,pointer);}
    // The existing TDLib receive thread remains the sole owner of returned pointers.
    private static unsafe bool ReceiveServiceCenter(byte* pointer,int client,long request)
    {
        if(!_hostRequests.TryGetValue(request,out var pending)||pending.ClientId!=client||!_hostRequests.TryRemove(request,out _))return false;
        int length=0;
        while(length<=CommandProtocol.MaxCharacters*4&&pointer[length]!=0)length++;
        if(length>CommandProtocol.MaxCharacters*4)pending.Completion.TrySetException(new InvalidOperationException("Результат Telegram слишком большой. Уточните поиск."));
        else pending.Completion.TrySetResult(Marshal.PtrToStringUTF8((IntPtr)pointer,length)!);
        return true;
    }
}
#endif
