// SPDX-License-Identifier: GPL-3.0-only
using System.IO;
using System.Net;
using System.Text;
using System.Text.Json;
using NAudio.CoreAudioApi;
using ServiceCenter.Speech;

namespace ServiceCenter.SpeechSender;

// An inherited input pipe belongs to one local operator process. No key or device on the command line.
internal static class ManagedSession
{
    sealed record Request(string Pairing,string Model,string Device,int Channel);
    internal static async Task<int> Run()
    {
        if(!Console.IsInputRedirected||!Console.IsOutputRedirected)return 2;
        try
        {
            using var reader=new StreamReader(Console.OpenStandardInput(),Encoding.UTF8);
            using var writer=new StreamWriter(Console.OpenStandardOutput(),new UTF8Encoding(false)){AutoFlush=true};
            var line=await reader.ReadLineAsync();
            if(line==null||line.Length>12000)return 2;
            var request=JsonSerializer.Deserialize<Request>(line)??throw new InvalidDataException();
            var address=SpeechPairing.Parse(request.Pairing);
            if(!IPAddress.IsLoopback(IPAddress.Parse(address.Host))||!Path.IsPathFullyQualified(request.Model)
                ||!File.Exists(request.Model)||string.IsNullOrWhiteSpace(request.Device))return 2;
            using(var devices=new MMDeviceEnumerator())
            using(var device=devices.GetDevice(request.Device))
            using(var client=device.AudioClient)
                if(device.DataFlow!=DataFlow.Capture||device.State!=DeviceState.Active||
                    request.Channel<0||request.Channel>client.MixFormat.Channels)return 3;
            using var stop=new CancellationTokenSource();
            var parent=Task.Run(async()=>{await reader.ReadLineAsync();});
            var session=new RecognitionSession();
            session.Started+=()=>writer.WriteLine("ready");
            var job=Task.Run(()=>session.Run(address,request.Model,request.Device,request.Channel-1,
                Math.Clamp(Environment.ProcessorCount/2,1,4),stop.Token));
            await Task.WhenAny(parent,job);
            stop.Cancel();
            try{await job;}catch(OperationCanceledException)when(stop.IsCancellationRequested){}
            return parent.IsCompleted?0:4;
        }
        catch(Exception){return 5;}
    }
}
