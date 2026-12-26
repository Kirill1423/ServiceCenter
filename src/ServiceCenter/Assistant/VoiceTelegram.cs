// SPDX-License-Identifier: GPL-3.0-only
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using ServiceCenter.Components;
using Whisper.net;
using Whisper.net.LibraryLoader;

namespace ServiceCenter;

public sealed partial class MainWindow
{
    static readonly SemaphoreSlim voiceSlot=new(1,1);

    async Task<string> PhoneVoice(string path,CancellationToken ct)
    {
        var files=Packages;
        var module=ComponentPackage.Speech;
        var root=Path.GetDirectoryName(files.Entry(module))!;
        var model=state.CaptionModel switch{"base"=>ComponentPackage.Base,"small"=>ComponentPackage.Small,_=>null};
        string weights=model==null?Path.Combine(root,"models","ggml-tiny.bin"):files.Entry(model);
        string binding=Path.Combine(root,"Whisper.net.dll");
        string opus=Path.Combine(AppContext.BaseDirectory,"Unigram","opus.dll");
        if(files.Version(module)!=module.Version||!File.Exists(binding)||!File.Exists(weights)||!File.Exists(opus))
            throw new FileNotFoundException();
        using var limit=CancellationTokenSource.CreateLinkedTokenSource(ct);
        limit.CancelAfter(TimeSpan.FromSeconds(90));
        var token=limit.Token;
        if(!await voiceSlot.WaitAsync(0,token))throw new InvalidOperationException();
        try
        {
            return await Task.Run(async ()=>{
                var samples=VoiceOpus.Decode(path,opus,token);
                try
                {
                    // Whisper.net 1.9.1 resolves runtimes relative to the supplied assembly location.
                    RuntimeOptions.LibraryPath=binding;
                    RuntimeOptions.RuntimeLibraryOrder=System.Runtime.Intrinsics.X86.Avx2.IsSupported&&System.Runtime.Intrinsics.X86.Fma.IsSupported?
                        [RuntimeLibrary.Cpu,RuntimeLibrary.CpuNoAvx]:[RuntimeLibrary.CpuNoAvx];
                    using var factory=WhisperFactory.FromPath(weights,new WhisperFactoryOptions{UseGpu=false});
                    using var processor=factory.CreateBuilder().WithLanguage("auto").WithThreads(3).WithNoContext()
                        .WithNoSpeechThreshold(.6f).Build();
                    var result=new StringBuilder();
                    await foreach(var segment in processor.ProcessAsync(samples,token))
                    {
                        result.Append(segment.Text);
                        if(result.Length>3500)throw new InvalidDataException();
                    }
                    token.ThrowIfCancellationRequested();
                    return result.ToString().Trim();
                }
                finally{Array.Clear(samples);}
            },token);
        }
        finally{voiceSlot.Release();}
    }
}

// Telegram voice notes contain a single Ogg logical stream with Opus mapping family zero.
internal static class VoiceOpus
{
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    delegate IntPtr Create(int rate,int channels,out int error);
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    delegate int Read(IntPtr decoder,[In] byte[] bytes,int length,[Out] float[] pcm,int frames,int fec);
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    delegate void Destroy(IntPtr decoder);
    internal static float[] Decode(string path,string opus,CancellationToken token)
    {
        using var input=new BinaryReader(File.OpenRead(path));
        if(input.BaseStream.Length is < 48 or > 8*1024*1024)throw new InvalidDataException();
        IntPtr module=NativeLibrary.Load(opus);
        try
        {
            T Export<T>(string name) where T:Delegate=>Marshal.GetDelegateForFunctionPointer<T>(NativeLibrary.GetExport(module,name));
            var create=Export<Create>("opus_decoder_create");
            var read=Export<Read>("opus_decode_float");
            var destroy=Export<Destroy>("opus_decoder_destroy");
            var decoder=create(16000,1,out var error);
            if(decoder==IntPtr.Zero||error!=0)throw new InvalidDataException();
            const int max=16000*120;
            var pcm=new float[1920];
            var data=new float[max+1920];
            try
            {
                byte[] packet=new byte[65536];
                int used=0,sequence=0,count=0,position=0,skip=0;
                uint serial=0;
                bool end=false;
                while(!end)
                {
                    token.ThrowIfCancellationRequested();
                    if(input.ReadUInt32()!=0x5367674f||input.ReadByte()!=0)throw new InvalidDataException();
                    byte flags=input.ReadByte();
                    if((flags&~7)!=0||((flags&1)!=0)!=(used>0)||((flags&2)!=0)!=(sequence==0))throw new InvalidDataException();
                    end=(flags&4)!=0;
                    input.ReadInt64();
                    uint stream=input.ReadUInt32();
                    if(sequence==0)serial=stream;
                    if(serial!=stream||input.ReadUInt32()!=sequence++)throw new InvalidDataException();
                    input.ReadUInt32();
                    var sizes=input.ReadBytes(input.ReadByte());
                    foreach(byte size in sizes)
                    {
                        if(used+size>packet.Length||input.Read(packet,used,size)!=size)throw new InvalidDataException();
                        used+=size;
                        if(size==255)continue;
                        if(count==0)
                        {
                            if(used<19||!packet.AsSpan(0,8).SequenceEqual("OpusHead"u8)||packet[8]!=1||packet[9] is not (1 or 2)||packet[18]!=0)
                                throw new InvalidDataException();
                            skip=BitConverter.ToUInt16(packet,10)/3;
                        }
                        else if(count==1)
                        {
                            if(used<8||!packet.AsSpan(0,8).SequenceEqual("OpusTags"u8))throw new InvalidDataException();
                        }
                        else
                        {
                            if(used==0)throw new InvalidDataException();
                            int frames=read(decoder,packet,used,pcm,pcm.Length,0);
                            if(frames<=0||position+frames>data.Length)throw new InvalidDataException();
                            Array.Copy(pcm,0,data,position,frames);position+=frames;
                        }
                        used=0;count++;
                    }
                }
                if(used!=0||input.BaseStream.Position!=input.BaseStream.Length||position<=skip)throw new InvalidDataException();
                return data[skip..Math.Min(position,skip+max)];
            }
            finally{destroy(decoder);Array.Clear(pcm);Array.Clear(data);}
        }
        finally{NativeLibrary.Free(module);}
    }
}
