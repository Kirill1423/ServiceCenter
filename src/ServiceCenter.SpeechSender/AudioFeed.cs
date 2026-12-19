using System.Threading.Channels;
using NAudio.CoreAudioApi;
using NAudio.Wave;
using NAudio.Wave.SampleProviders;

namespace ServiceCenter.SpeechSender;

public sealed record AudioChunk(float[] Samples,DateTimeOffset End,double Rms);
public sealed class AudioWindows
{
    public const int Rate=16000,Window=Rate*4,Overlap=Rate;
    readonly float[] buffer=new float[Window];int count;
    public void Add(ReadOnlySpan<float> samples,Action<AudioChunk> completed)
    {
        while(samples.Length>0)
        {
            int take=Math.Min(Window-count,samples.Length);samples[..take].CopyTo(buffer.AsSpan(count));count+=take;samples=samples[take..];
            if(count!=Window)continue;var copy=buffer.ToArray();double energy=0;foreach(float sample in copy)energy+=sample*sample;completed(new(copy,DateTimeOffset.UtcNow,Math.Sqrt(energy/copy.Length)));Array.Copy(buffer,Window-Overlap,buffer,0,Overlap);count=Overlap;
        }
    }
    public void Clear(){Array.Clear(buffer);count=0;}
}
sealed class ChannelSelection(ISampleProvider source,int selected):ISampleProvider
{
    readonly int channels=source.WaveFormat.Channels;float[] input=[];
    public WaveFormat WaveFormat {get;}=WaveFormat.CreateIeeeFloatWaveFormat(source.WaveFormat.SampleRate,1);
    public int Read(float[] buffer,int offset,int count)
    {
        if(input.Length<count*channels)input=new float[count*channels];int read=source.Read(input,0,count*channels)/channels;
        for(int i=0;i<read;i++){float value=0;if(selected>=0)value=input[i*channels+Math.Min(selected,channels-1)];else{for(int channel=0;channel<channels;channel++)value+=input[i*channels+channel];value/=channels;}buffer[offset+i]=float.IsFinite(value)?Math.Clamp(value,-1,1):0;}return read;
    }
}
public sealed class AudioFeed:IDisposable
{
    readonly MMDevice device;readonly WasapiCapture capture;readonly BufferedWaveProvider buffer;readonly ISampleProvider samples;readonly AudioWindows windows=new();readonly float[] block=new float[2048];
    readonly TaskCompletionSource completed=new(TaskCreationOptions.RunContinuationsAsynchronously);readonly object gate=new();bool disposed;
    public Channel<AudioChunk> Chunks {get;} public Task Completion=>completed.Task;public long Dropped;public double Level;
    public AudioFeed(string deviceId,int selected)
    {
        Chunks=Channel.CreateBounded<AudioChunk>(new BoundedChannelOptions(1){FullMode=BoundedChannelFullMode.DropOldest,SingleReader=false,SingleWriter=true},chunk=>{Array.Clear(chunk.Samples);Interlocked.Increment(ref Dropped);});
        using var devices=new MMDeviceEnumerator();device=devices.GetDevice(deviceId);capture=new WasapiCapture(device);
        if(selected>=capture.WaveFormat.Channels){capture.Dispose();device.Dispose();throw new ArgumentException("Выбранный канал недоступен / Обраний канал недоступний");}
        buffer=new BufferedWaveProvider(capture.WaveFormat){ReadFully=false,DiscardOnBufferOverflow=true,BufferDuration=TimeSpan.FromSeconds(2)};
        samples=new WdlResamplingSampleProvider(new ChannelSelection(buffer.ToSampleProvider(),selected),AudioWindows.Rate);
        capture.DataAvailable+=OnData;capture.RecordingStopped+=(_,e)=>{Chunks.Writer.TryComplete(e.Exception);if(e.Exception!=null)completed.TrySetException(e.Exception);else completed.TrySetResult();};
    }
    void OnData(object? sender,WaveInEventArgs e)
    {
        lock(gate){if(disposed)return;
        try
        {
            buffer.AddSamples(e.Buffer,0,e.BytesRecorded);int read;
            while((read=samples.Read(block,0,block.Length))>0)
            {
                double peak=0;for(int i=0;i<read;i++)peak=Math.Max(peak,Math.Abs(block[i]));Volatile.Write(ref Level,Math.Min(1,peak));windows.Add(block.AsSpan(0,read),chunk=>Chunks.Writer.TryWrite(chunk));
            }
        }catch(Exception error){Chunks.Writer.TryComplete(error);completed.TrySetException(error);}}
    }
    public void Start()=>capture.StartRecording();
    public void Dispose(){lock(gate){if(disposed)return;disposed=true;windows.Clear();buffer.ClearBuffer();Array.Clear(block);Chunks.Writer.TryComplete();}try{capture.StopRecording();}finally{capture.Dispose();device.Dispose();while(Chunks.Reader.TryRead(out var chunk))Array.Clear(chunk.Samples);completed.TrySetResult();}}
}
