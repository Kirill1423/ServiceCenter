// SPDX-License-Identifier: GPL-3.0-only
using System.IO.Pipes;
using System.Text;

namespace ServiceCenter.Speech;

// The optional recognizer asks the running application on this PC only, when Start is pressed.
public static class LocalSpeechLink
{
    const string PipeName="ServiceCenter.LocalSpeech.v1";
    public static async Task Serve(SpeechPairing pairing,CancellationToken token)
    {
        var bytes=Encoding.ASCII.GetBytes(pairing.Encode());
        while(!token.IsCancellationRequested)
        {
            using var pipe=new NamedPipeServerStream(PipeName,PipeDirection.Out,1,PipeTransmissionMode.Byte,
                PipeOptions.Asynchronous|PipeOptions.CurrentUserOnly);
            await pipe.WaitForConnectionAsync(token);
            try{await pipe.WriteAsync(bytes,token);}
            catch(IOException){}
        }
    }
    public static async Task<SpeechPairing> Read(CancellationToken token)
    {
        using var timeout=CancellationTokenSource.CreateLinkedTokenSource(token);
        timeout.CancelAfter(TimeSpan.FromSeconds(3));
        using var pipe=new NamedPipeClientStream(".",PipeName,PipeDirection.In,PipeOptions.Asynchronous|PipeOptions.CurrentUserOnly);
        await pipe.ConnectAsync(2000,timeout.Token);
        var bytes=new byte[2049];
        int size=0;
        while(size<bytes.Length)
        {
            var n=await pipe.ReadAsync(bytes.AsMemory(size),timeout.Token);
            if(n==0)break;
            size+=n;
        }
        var pairing=SpeechPairing.Parse(Encoding.ASCII.GetString(bytes,0,size));
        if(pairing.Host!="127.0.0.1")throw new InvalidDataException();
        return pairing;
    }
}
