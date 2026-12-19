// SPDX-License-Identifier: GPL-3.0-only
using System.IO;
using System.IO.Pipes;
using System.Runtime.InteropServices;
using System.Text.Json;

namespace ServiceCenter.Telegram.Unigram;

public sealed class UnigramCommands(string pipeName,int processId)
{
    [DllImport("kernel32.dll",SetLastError=true)]static extern bool GetNamedPipeServerProcessId(Microsoft.Win32.SafeHandles.SafePipeHandle pipe,out uint process);
    public async Task<JsonElement> Send<T>(string kind,T data,CancellationToken token)
    {
        var request=CommandProtocol.Create(kind,data);
        using var timeout=CancellationTokenSource.CreateLinkedTokenSource(token);timeout.CancelAfter(TimeSpan.FromSeconds(90));
        try
        {
        using var pipe=new NamedPipeClientStream(".",pipeName+".commands",PipeDirection.InOut,PipeOptions.Asynchronous);
        await pipe.ConnectAsync(timeout.Token).ConfigureAwait(false);
        if(!GetNamedPipeServerProcessId(pipe.SafePipeHandle,out uint server)||server!=processId)throw new InvalidDataException("Unexpected Unigram command server.");
        using var reader=new StreamReader(pipe);using var writer=new StreamWriter(pipe);
        await CommandProtocol.Write(writer,request,timeout.Token).ConfigureAwait(false);
        var reply=await CommandProtocol.Read<ClientResult>(reader,timeout.Token).ConfigureAwait(false);
        if(reply.Id!=request.Id)throw new InvalidDataException("Unexpected Unigram command reply.");
        if(!reply.Success)throw new IOException(reply.Error??"Unigram could not complete the command.");
        return reply.Data;
        }
        catch(OperationCanceledException)when(!token.IsCancellationRequested){throw new TimeoutException("Telegram не ответил вовремя.");}
    }
}
