// SPDX-License-Identifier: GPL-3.0-only
using Windows.Media.Core;
using Windows.Media.Playback;

namespace ServiceCenter;

internal sealed partial class VideoSession
{
    public bool UseComposition {get;init;}
    MediaPlayer? native;
    MediaSource? nativeSource;
    MediaPlayerSurface? composition;

    void OpenComposition()
    {
        deadline=DateTime.UtcNow.AddSeconds(10);
        try
        {
            var media=native=new MediaPlayer{AutoPlay=false,IsMuted=muted};
            media.CommandManager.IsEnabled=false;
            composition=media.GetSurface(VideoView.ForThread());
            void Post(Action action)=>timer.Dispatcher.BeginInvoke(()=>{
                if(!disposed&&native==media)action();
            });
            media.MediaFailed+=(_,_)=>Post(CompositionFailed);
            media.MediaEnded+=(_,_)=>Post(()=>{if(Ready&&Playing)Finish();});
            media.MediaOpened+=(_,_)=>Post(()=>{
                if(media.PlaybackSession.NaturalVideoWidth==0){CompositionFailed();return;}
                Duration=media.PlaybackSession.NaturalDuration.TotalSeconds;
                Preview?.Invoke(Mirror()!);
                Ready=true;Changed?.Invoke();
            });
            nativeSource=MediaSource.CreateFromUri(new Uri(source,UriKind.Absolute));
            media.Source=nativeSource;
        }
        catch(Exception error){System.Diagnostics.Trace.WriteLine(error);CompositionFailed();}
    }
    void CompositionFailed()
    {
        if(disposed)return;
        if(Ready){Fail("composition");return;}
        CloseComposition();
        OpenWpf();
    }
    void CloseComposition()
    {
        var media=native;native=null;
        media?.Pause();
        composition?.Dispose();composition=null;
        media?.Dispose();nativeSource?.Dispose();nativeSource=null;
    }
}
