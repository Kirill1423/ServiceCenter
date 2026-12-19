using System.IO;
using NAudio.Wave;
using NVorbis;

namespace ServiceCenter;

public static class MusicAudio
{
    public static WaveStream Open(string path) => Path.GetExtension(path).Equals(".ogg",StringComparison.OrdinalIgnoreCase)
        ? new VorbisStream(path) : new AudioFileReader(path);

    public static Task ExportWaveAsync(string source,string target,CancellationToken token)=>Task.Run(()=>
    {
        token.ThrowIfCancellationRequested();
        if(!ServiceCenter.Telegram.Unigram.SelectedVideo.Supported(Path.GetFileName(source))||
            !string.Equals(Path.GetExtension(target),".wav",StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException("Выберите локальное видео и файл WAV.");
        var destination=Path.GetFullPath(target);
        var temp=Path.Combine(Path.GetDirectoryName(destination)!,Guid.NewGuid().ToString("N")+".tmp");
        using var stream=Open(source);
        var pcm=stream.ToSampleProvider().ToWaveProvider16();
        var buffer=new byte[8192*pcm.WaveFormat.BlockAlign];
        try
        {
            using(var writer=new WaveFileWriter(temp,pcm.WaveFormat))
            {
                int count;
                while((count=pcm.Read(buffer,0,buffer.Length))>0)
                {
                    token.ThrowIfCancellationRequested();
                    if(writer.Length+count>uint.MaxValue-128)throw new InvalidDataException("WAV > 4 GB");
                    writer.Write(buffer,0,count);
                }
                if(writer.Length==0)throw new InvalidDataException("Нет звуковой дорожки / Немає звукової доріжки");
            }
            token.ThrowIfCancellationRequested();
            File.Move(temp,destination,true);
        }
        finally{if(File.Exists(temp))File.Delete(temp);}
    },token);

    public static float[] Peaks(string path,CancellationToken token)
    {
        using var stream=Open(path);
        var peaks=new float[1600];
        var bytes=new byte[32768];
        var samples=new float[8192];
        long position=0,total=Math.Max(1,stream.Length/4);
        int read;
        while((read=stream.Read(bytes,0,bytes.Length))>0)
        {
            token.ThrowIfCancellationRequested();
            Buffer.BlockCopy(bytes,0,samples,0,read);
            for(int i=0;i<read/4;i++,position++)
            {
                int bin=(int)Math.Min(peaks.Length-1,position*peaks.Length/total);
                if(float.IsFinite(samples[i]))peaks[bin]=Math.Max(peaks[bin],Math.Min(1,Math.Abs(samples[i])));
            }
        }
        return peaks;
    }
    sealed class VorbisStream:WaveStream
    {
        readonly VorbisReader reader;
        readonly object gate=new();
        readonly WaveFormat format;
        float[] buffer=Array.Empty<float>();
        public VorbisStream(string path){reader=new VorbisReader(path);format=WaveFormat.CreateIeeeFloatWaveFormat(reader.SampleRate,reader.Channels);}
        public override WaveFormat WaveFormat=>format;
        public override long Length=>reader.TotalSamples*format.BlockAlign;
        public override long Position
        {
            get{lock(gate)return reader.SamplePosition*format.BlockAlign;}
            set{lock(gate)reader.SamplePosition=Math.Clamp(value/format.BlockAlign,0,reader.TotalSamples);}
        }
        public override int Read(byte[] bytes,int offset,int count)
        {
            lock(gate)
            {
                int samples=count/format.BlockAlign*format.Channels;
                if(buffer.Length<samples)buffer=new float[samples];
                int read=reader.ReadSamples(buffer,0,samples);
                Buffer.BlockCopy(buffer,0,bytes,offset,read*4);
                return read*4;
            }
        }
        protected override void Dispose(bool disposing){if(disposing)reader.Dispose();base.Dispose(disposing);}
    }
}

public sealed class MusicEngine:IDisposable
{
    readonly Func<IWavePlayer> createPlayer;
    readonly SynchronizationContext? context;
    IWavePlayer? player;
    WaveStream? reader;
    public string? Path {get;private set;}
    public bool IsPlaying {get;private set;}
    public bool IsPaused {get;private set;}
    public TimeSpan Duration=>reader?.TotalTime??TimeSpan.Zero;
    public TimeSpan Position=>reader?.CurrentTime??TimeSpan.Zero;
    public event Action? Ended;
    public event Action<string>? Failed;
    public MusicEngine(Func<IWavePlayer>? factory=null,SynchronizationContext? callbackContext=null)
    {
        createPlayer=factory??(()=>new WaveOutEvent{DesiredLatency=150});
        context=callbackContext??SynchronizationContext.Current;
    }

    public void Load(string path)
    {
        // Opening first preserves the current track if the replacement cannot be decoded.
        WaveStream next=MusicAudio.Open(path);
        try
        {
            if(next.TotalTime<=TimeSpan.Zero)throw new InvalidDataException("Нет звуковой дорожки / Немає звукової доріжки");
            Stop();
        }
        catch{next.Dispose();throw;}
        reader?.Dispose();
        reader=next;Path=System.IO.Path.GetFullPath(path);IsPaused=false;
    }
    public void Play()
    {
        if(reader==null)throw new InvalidOperationException("Выберите музыкальный файл / Оберіть музичний файл");
        if(IsPlaying)return;
        if(reader.CurrentTime>=reader.TotalTime)reader.CurrentTime=TimeSpan.Zero;
        try
        {
            if(player==null)
            {
                var next=createPlayer();
                try{next.Init(reader.ToSampleProvider().ToWaveProvider16());}
                catch{next.Dispose();throw;}
                player=next;
                next.PlaybackStopped+=(sender,args)=>
                {
                    void Complete(object? unused)
                    {
                        if(!ReferenceEquals(player,next)||!IsPlaying)return;
                        IsPlaying=false;IsPaused=false;
                        if(args.Exception!=null)Failed?.Invoke(args.Exception.Message);
                        else Ended?.Invoke();
                    }
                    if(context!=null)context.Post(Complete,null);else Complete(null);
                };
            }
            IsPlaying=true;IsPaused=false;player.Play();
        }
        catch{IsPlaying=false;IsPaused=false;throw;}
    }
    public void Pause(){if(!IsPlaying)return;IsPlaying=false;IsPaused=true;player?.Pause();}
    public void Stop()
    {
        IsPlaying=false;IsPaused=false;
        var old=player;player=null;old?.Stop();old?.Dispose();
        if(reader!=null)reader.CurrentTime=TimeSpan.Zero;
    }
    public void Seek(TimeSpan time)
    {
        if(reader==null)return;
        bool resume=IsPlaying;
        // Dispose buffered output so seeking cannot replay audio from the old position.
        IsPlaying=false;player?.Stop();player?.Dispose();player=null;
        reader.CurrentTime=TimeSpan.FromSeconds(Math.Clamp(time.TotalSeconds,0,Duration.TotalSeconds));
        if(resume)Play();
    }
    public void Unload(){Stop();reader?.Dispose();reader=null;Path=null;}
    public void Dispose()=>Unload();
}

