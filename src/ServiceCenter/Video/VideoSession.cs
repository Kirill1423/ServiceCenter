// SPDX-License-Identifier: GPL-3.0-only
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;
using ServiceCenter.Telegram.Unigram;

namespace ServiceCenter;

internal sealed partial class VideoSession(string source,string root) : IDisposable
{
    MediaPlayer? player;
    DrawingImage? frame;
    readonly DispatcherTimer timer=new(){Interval=TimeSpan.FromMilliseconds(200)};
    bool disposed,muted;
    DateTime deadline;
    public string Source=>source;
    public bool Online=>SelectedVideo.ParseLink(source)!=null;
    public bool Ready{get;private set;}
    public bool Playing{get;private set;}
    public double Position{get;private set;}
    public double Duration{get;private set;}
    public bool Muted {get=>muted;set{muted=value;if(player!=null)player.IsMuted=value;if(native!=null)native.IsMuted=value;Send("mute",value?1:0);}}
    public event Action<FrameworkElement>? Preview;
    public event Action? Changed,Ended,Progress;
    public event Action<string>? Failed;
    public FrameworkElement? Mirror()=>composition!=null?new VideoView(composition,error=>{
        System.Diagnostics.Trace.WriteLine(error);
        if(!disposed&&composition!=null)CompositionFailed();
    }):frame==null?null:new Image{Source=frame,Stretch=Stretch.Uniform};
    public void Open()
    {
        if(disposed)return;
        timer.Tick+=Tick;
        timer.Start();
        if(Online||Path.GetExtension(source).Equals(".webm",StringComparison.OrdinalIgnoreCase)){OpenBrowser();return;}
        if(UseComposition)OpenComposition();else OpenWpf();
    }
    void OpenWpf()
    {
        deadline=DateTime.UtcNow.AddSeconds(12);
        try
        {
            var media=player=new MediaPlayer{ScrubbingEnabled=true,IsMuted=muted};
            media.MediaFailed+=(_,_)=>{if(media==player){if(!Ready)OpenBrowser();else Fail("media");}};
            media.MediaEnded+=(_,_)=>{if(media==player&&Ready&&Playing)Finish();};
            media.MediaOpened+=(_,_)=>
            {
                if(media!=player)return;
                if(!media.HasVideo||media.NaturalVideoWidth<1||media.NaturalVideoHeight<1){OpenBrowser();return;}
                Duration=media.NaturalDuration.HasTimeSpan?media.NaturalDuration.TimeSpan.TotalSeconds:0;
                frame=new DrawingImage(new VideoDrawing{Player=media,Rect=new Rect(0,0,media.NaturalVideoWidth,media.NaturalVideoHeight)});
                media.Pause();media.Position=TimeSpan.Zero;
                Preview?.Invoke(Mirror()!);Ready=true;Changed?.Invoke();
            };
            media.Open(new Uri(source,UriKind.Absolute));
        }
        catch{OpenBrowser();}
    }
    void Tick(object? sender,EventArgs args)
    {
        if(disposed)return;
        if(!Ready&&DateTime.UtcNow>deadline){if(native!=null)CompositionFailed();else if(player!=null)OpenBrowser();else Fail("timeout");return;}
        if(!Ready||!Playing)return;
        if(native!=null)Position=native.PlaybackSession.Position.TotalSeconds;
        else if(player!=null)Position=player.Position.TotalSeconds;
        else return;
        if(Duration>0&&Position>=Duration){Finish();return;}
        if(Progress!=null)Progress.Invoke();else Changed?.Invoke();
    }
    public void Play()
    {
        if(disposed||!Ready)return;
        if(native!=null){native.Play();Playing=true;}
        else if(player!=null){player.Play();Playing=true;}
        else Send("play");
        Changed?.Invoke();
    }
    public void Pause()
    {
        if(disposed||!Ready)return;
        if(native!=null){native.Pause();Position=native.PlaybackSession.Position.TotalSeconds;}
        player?.Pause();Send("pause");Playing=false;Changed?.Invoke();
    }
    public void Seek(double time)
    {
        if(disposed||!Ready||Duration<=0||!double.IsFinite(time))return;
        Position=Math.Clamp(time,0,Duration);
        if(native!=null)native.PlaybackSession.Position=TimeSpan.FromSeconds(Position);
        else if(player!=null)player.Position=TimeSpan.FromSeconds(Position);
        else Send("seek",Position);
        Changed?.Invoke();
    }
    public void Stop()
    {
        if(!Ready||disposed)return;
        if(Online){Playing=false;Position=0;Send("stop");Changed?.Invoke();}
        else{Pause();Seek(0);}
    }
    void Finish(){Playing=false;Position=0;Ended?.Invoke();}
    void Fail(string reason){if(!disposed){timer.Stop();Ready=Playing=false;Failed?.Invoke(reason);}}
    void ReleaseNative(){var old=player;player=null;frame=null;old?.Close();}
    public void Dispose()
    {
        if(disposed)return;
        disposed=true;timer.Stop();timer.Tick-=Tick;
        CloseComposition();ReleaseNative();CloseBrowser();
    }
}
