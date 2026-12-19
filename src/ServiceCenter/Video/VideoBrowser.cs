// SPDX-License-Identifier: GPL-3.0-only
using System.IO;
using System.Text.Json;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.Wpf;
using ServiceCenter.Telegram.Unigram;

namespace ServiceCenter;

internal sealed partial class VideoSession
{
    WebView2? browser;
    string? pageFolder;
    // Match the application identifier used for Windows installation.
    const string Host="89dc1a88-be65-48a2-a965-5afc40da5961";
    public bool SingleSurface=>browser!=null;

    async void OpenBrowser()
    {
        if(disposed||browser!=null)return;
        ReleaseNative();deadline=DateTime.UtcNow.AddSeconds(28);
        try
        {
            var id=SelectedVideo.ParseLink(source);
            pageFolder=Path.Combine(root,Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(pageFolder);
            string page=Path.Combine(pageFolder,"index.html");
            string url=id==null?new Uri(page).AbsoluteUri:"https://"+Host+"/index.html";
            File.WriteAllText(page,Html(id,id==null?new Uri(source).AbsoluteUri:null));
            var view=browser=new WebView2{DefaultBackgroundColor=System.Drawing.Color.Black};
            Preview?.Invoke(view);
            var environment=await CoreWebView2Environment.CreateAsync(null,Path.Combine(root,"profile"),
                new CoreWebView2EnvironmentOptions("--autoplay-policy=no-user-gesture-required"));
            if(disposed)return;
            await view.EnsureCoreWebView2Async(environment);
            if(disposed)return;
            var core=view.CoreWebView2;
            core.Settings.IsStatusBarEnabled=false;core.Settings.AreDevToolsEnabled=false;
            core.Settings.AreDefaultContextMenusEnabled=false;core.Settings.AreHostObjectsAllowed=false;
            core.Settings.IsPasswordAutosaveEnabled=false;core.Settings.IsGeneralAutofillEnabled=false;
            core.Settings.IsZoomControlEnabled=false;core.Settings.AreBrowserAcceleratorKeysEnabled=false;
            core.PermissionRequested+=(_,e)=>e.State=CoreWebView2PermissionState.Deny;
            core.NewWindowRequested+=(_,e)=>e.Handled=true;
            core.DownloadStarting+=(_,e)=>e.Cancel=true;
            core.NavigationStarting+=(_,e)=>{if(e.Uri!=url)e.Cancel=true;};
            core.ProcessFailed+=(_,_)=>Fail("media");
            if(id!=null)
            {
                core.SetVirtualHostNameToFolderMapping(Host,pageFolder,CoreWebView2HostResourceAccessKind.DenyCors);
                core.AddWebResourceRequestedFilter("https://www.youtube.com/embed/*",CoreWebView2WebResourceContext.Document);
                core.WebResourceRequested+=(_,e)=>e.Request.Headers.SetHeader("Referer","https://"+Host+"/");
            }
            core.WebMessageReceived+=(_,e)=>
            {
                if(disposed||e.Source!=url)return;
                try
                {
                    using var data=JsonDocument.Parse(e.WebMessageAsJson);
                    var message=data.RootElement;
                    string? kind=message.GetProperty("kind").GetString();
                    if(kind=="error"){Fail(id==null?"media":"youtube");return;}
                    if(kind=="ended"){if(Ready)Finish();return;}
                    if(kind!="state")return;
                    double pos=message.GetProperty("position").GetDouble(),length=message.GetProperty("duration").GetDouble();
                    if(!double.IsFinite(length)||!double.IsFinite(pos)||length<0||pos<0)return;
                    bool first=!Ready;Ready=true;
                    Playing=message.GetProperty("playing").GetBoolean();Position=pos;Duration=length;
                    if(first&&muted)Send("mute",1);
                    Changed?.Invoke();
                }
                catch(Exception ex)when(ex is JsonException or InvalidOperationException or KeyNotFoundException or FormatException){Fail("media");}
            };
            core.Navigate(url);
        }
        catch(WebView2RuntimeNotFoundException){Fail("runtime");}
        catch(Exception){Fail("media");}
    }
    void Send(string command,double value=0)
    {
        if(disposed||!Ready||browser==null)return;
        try{browser.CoreWebView2?.PostWebMessageAsJson(JsonSerializer.Serialize(new{command,value}));}
        catch(InvalidOperationException){Fail("media");}
        catch(System.Runtime.InteropServices.COMException){Fail("media");}
    }
    void CloseBrowser()
    {
        browser?.Dispose();browser=null;
        if(pageFolder==null)return;
        try{File.Delete(Path.Combine(pageFolder,"index.html"));Directory.Delete(pageFolder);}
        catch(Exception ex)when(ex is IOException or UnauthorizedAccessException){}
    }
    // The only remote input is a validated video ID. A local page gets no network access or external script.
    static string Html(string? id,string? file)
    {
        string policy=id==null?"<meta http-equiv=\"Content-Security-Policy\" content=\"default-src 'none'; script-src 'unsafe-inline'; style-src 'unsafe-inline'; media-src file:\">":"";
        const string common="""
            <meta name="referrer" content="strict-origin-when-cross-origin">
            <style>html,body,iframe,video,#player{margin:0;width:100%;height:100%;border:0;background:black;overflow:hidden;display:block;object-fit:contain}</style>
            <div id="player"></div><script>
            const send=(kind,position=0,duration=0,playing=false)=>chrome.webview.postMessage({kind,position,duration,playing});
            const listen=fn=>chrome.webview.addEventListener("message",e=>fn(e.data.command,e.data.value));
            """;
        string player=id==null ? $$$"""
            const v=document.createElement('video');
            document.getElementById('player').replaceWith(v);
            const report=()=>{if(v.readyState>=2&&!v.ended)send("state",v.currentTime,Number.isFinite(v.duration)?v.duration:0,!v.paused);};
            v.onloadeddata=()=>v.videoWidth?report():send("error");
            v.onplaying=v.onpause=v.onseeked=report;
            v.onerror=()=>send("error");
            v.onended=()=>send("ended");
            v.playsInline=true;v.preload="auto";v.disablePictureInPicture=true;
            v.src={{{JsonSerializer.Serialize(file)}}};
            listen((command,value)=>{
                if(command==="play")v.play().catch(e=>{if(e.name!=="AbortError")send("error");});
                if(command==="pause")v.pause();
                if(command==="seek")v.currentTime=value;
                if(command==="mute")v.muted=!!value;
            });
            setInterval(report,250);
            </script>
            """ : $$$"""
            let v,ready=false;
            function report(){
                if(!ready)return;
                let duration=v.getDuration();
                send("state",Math.max(0,v.getCurrentTime()||0),Number.isFinite(duration)?duration:0,v.getPlayerState()===1);
            }
            function onYouTubeIframeAPIReady(){
                v=new YT.Player("player",{width:"100%",height:"100%",videoId:{{{JsonSerializer.Serialize(id)}}},
                    playerVars:{origin:location.origin,autoplay:0,playsinline:1,fs:0,rel:0},
                    events:{onReady:()=>{ready=true;report();},onError:()=>send("error"),
                        onStateChange:e=>e.data===0?send("ended"):report()}});
            }
            listen((command,value)=>{
                if(!ready)return;
                if(command==="play")v.playVideo();
                if(command==="pause")v.pauseVideo();
                if(command==="seek"){
                    const paused=v.getPlayerState()!==1;
                    v.seekTo(value,true);
                    if(paused)v.pauseVideo();
                }
                if(command==="stop")v.cueVideoById({{{JsonSerializer.Serialize(id)}}});
                if(command==="mute")value?v.mute():v.unMute();
            });
            setInterval(report,250);
            </script><script src="https://www.youtube.com/iframe_api" onerror="send('error')"></script>
            """;
        return "<!doctype html><meta charset=\"utf-8\">"+policy+common+player;
    }
}
