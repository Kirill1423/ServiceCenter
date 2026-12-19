// ServiceCenter integration, 2026-12-01. SPDX-License-Identifier: GPL-3.0-only
#if WINUI3
#nullable enable
using System;
using System.IO;
using System.IO.Pipes;
using System.Runtime.InteropServices;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Win32.SafeHandles;
using ServiceCenter.Telegram.Unigram;

namespace Telegram.Services;

public sealed partial class ClientCommandServer(string name,int owner,Func<ClientCommand,CancellationToken,Task<JsonElement>> execute)
{
    [LibraryImport("kernel32.dll",SetLastError=true)]private static partial int GetNamedPipeClientProcessId(SafePipeHandle pipe,out uint process);
    public async Task Run(CancellationToken stop)
    {
        while(!stop.IsCancellationRequested)
        {
            using var pipe=new NamedPipeServerStream(name+".commands",PipeDirection.InOut,1,PipeTransmissionMode.Byte,PipeOptions.Asynchronous|PipeOptions.CurrentUserOnly);
            try
            {
                await pipe.WaitForConnectionAsync(stop).ConfigureAwait(false);
                if(GetNamedPipeClientProcessId(pipe.SafePipeHandle,out uint caller)==0||caller!=owner)continue;
                using var timeout=CancellationTokenSource.CreateLinkedTokenSource(stop);timeout.CancelAfter(TimeSpan.FromSeconds(90));
                using var reader=new StreamReader(pipe);using var writer=new StreamWriter(pipe);
                ClientCommand request=CommandProtocol.Validate(await CommandProtocol.Read<ClientCommand>(reader,timeout.Token).ConfigureAwait(false));
                ClientResult result;
                try{result=CommandProtocol.Result(request.Id,await execute(request,timeout.Token).ConfigureAwait(false));}
                catch(Exception error)when(error is not OperationCanceledException){result=CommandProtocol.Failure(request.Id,error.Message);}
                await CommandProtocol.Write(writer,result,timeout.Token).ConfigureAwait(false);
            }
            catch(OperationCanceledException)when(stop.IsCancellationRequested){break;}
            catch(Exception error)when(error is IOException or InvalidDataException or JsonException or OperationCanceledException or UnauthorizedAccessException){/* One invalid/disconnected command cannot end the listener. */}
        }
    }
}
#endif
