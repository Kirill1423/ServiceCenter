using System.IO;
using System.IO.Compression;
using System.Text;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.Wpf;

namespace ServiceCenter.Telegram;
public sealed class TelegramMediaView:ContentControl,IDisposable
{
    readonly string file,name;readonly WebView2 browser=new();readonly string cacheRoot;readonly Func<string,string>? translate;string? temporary;bool disposed;
    string L(string text)=>translate?.Invoke(text)??text;
    public TelegramMediaView(string file,string name,string? cacheRoot=null,Func<string,string>? translate=null){this.file=file;this.name=name;this.cacheRoot=cacheRoot??Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"ServiceCenter","telegram","media");this.translate=translate;Loaded+=async(s,e)=>await Open();Content=new TextBlock{Text=L("Открытие вложения…"),Margin=new Thickness(15)};}
    async Task Open()
    {
        if(disposed||temporary!=null)return;
        try
        {
            string root=cacheRoot;
            Directory.CreateDirectory(root);temporary=Path.Combine(root,Guid.NewGuid().ToString("N"));Directory.CreateDirectory(temporary);
            string ext=Path.GetExtension(name).ToLowerInvariant();
            if(ext is not (".jpg" or ".jpeg" or ".png" or ".webp" or ".gif" or ".tgs" or ".mp4" or ".webm" or ".ogg" or ".mp3" or ".m4a" or ".wav"))throw new NotSupportedException("Это вложение можно сохранить через кнопку «Сохранить…». Просмотр этого формата ещё не поддерживается.");
            string element;
            if(ext==".tgs")
            {
                using var stream=File.OpenRead(file);using var gzip=new GZipStream(stream,CompressionMode.Decompress);using var memory=new MemoryStream();
                var buffer=new byte[8192];int count;
                while((count=gzip.Read(buffer))>0){if(memory.Length+count>8*1024*1024)throw new InvalidDataException("Стикер слишком большой.");memory.Write(buffer,0,count);}
                using var json=JsonDocument.Parse(memory.ToArray(),new JsonDocumentOptions{MaxDepth=64});
                string animation=JsonSerializer.Serialize(json.RootElement);
                using var script=typeof(TelegramMediaView).Assembly.GetManifestResourceStream("ServiceCenter.Telegram.lottie_light.min.js")??throw new FileNotFoundException("Компонент стикеров не найден.");
                using(var target=File.Create(Path.Combine(temporary,"lottie.js")))script.CopyTo(target);
                string js="lottie.loadAnimation({container:document.getElementById('sticker'),renderer:'svg',loop:true,autoplay:true,animationData:"+animation+"});";
                File.WriteAllText(Path.Combine(temporary,"start.js"),js,Encoding.UTF8);
                element="<div id='sticker' style='width:100%;height:100%'></div><script src='lottie.js'></script><script src='start.js'></script>";
            }
            else
            {
                File.Copy(file,Path.Combine(temporary,"media"+ext));
                element=ext is ".jpg" or ".jpeg" or ".png" or ".webp" or ".gif"?$"<img alt='Вложение' src='media{ext}'>":ext is ".mp4" or ".webm"?$"<video controls playsinline controlslist='nodownload noremoteplayback' disablepictureinpicture disableremoteplayback src='media{ext}'></video>":$"<audio controls controlslist='nodownload noremoteplayback' disableremoteplayback src='media{ext}'></audio>";
            }
            File.WriteAllText(Path.Combine(temporary,"index.html"),"<!doctype html><html lang='ru'><meta charset='utf-8'><meta http-equiv='Content-Security-Policy' content=\"default-src 'none'; script-src 'self'; style-src 'unsafe-inline'; img-src 'self' data:; media-src 'self'; font-src 'none'; connect-src 'none'; object-src 'none'; frame-src 'none'; base-uri 'none'; form-action 'none'\"><style>html,body{margin:0;width:100%;height:100%;background:#14191f;color:white;display:flex;align-items:center;justify-content:center}img,video{max-width:100%;max-height:100%;object-fit:contain}audio{width:90%}</style>"+element+"</html>",Encoding.UTF8);
            _=CoreWebView2Environment.GetAvailableBrowserVersionString();
            var environment=await CoreWebView2Environment.CreateAsync(null,Path.Combine(root,"webview"));if(disposed)return;
            Content=browser;await browser.EnsureCoreWebView2Async(environment);if(disposed)return;
            var core=browser.CoreWebView2;
            core.Settings.AreDevToolsEnabled=false;core.Settings.AreDefaultContextMenusEnabled=false;core.Settings.IsStatusBarEnabled=false;core.Settings.AreHostObjectsAllowed=false;core.Settings.IsWebMessageEnabled=false;core.Settings.IsPasswordAutosaveEnabled=false;core.Settings.IsGeneralAutofillEnabled=false;
            core.SetVirtualHostNameToFolderMapping("media.servicecenter.invalid",temporary,CoreWebView2HostResourceAccessKind.DenyCors);
            core.PermissionRequested+=(s,e)=>e.State=CoreWebView2PermissionState.Deny;core.NewWindowRequested+=(s,e)=>e.Handled=true;
            core.DownloadStarting+=(s,e)=>e.Cancel=true;
            core.NavigationStarting+=(s,e)=>{if(!e.Uri.StartsWith("https://media.servicecenter.invalid/",StringComparison.Ordinal))e.Cancel=true;};
            core.AddWebResourceRequestedFilter("*",CoreWebView2WebResourceContext.All);
            core.WebResourceRequested+=(s,e)=>{if(!e.Request.Uri.StartsWith("https://media.servicecenter.invalid/",StringComparison.Ordinal)&&!e.Request.Uri.StartsWith("data:",StringComparison.Ordinal))e.Response=core.Environment.CreateWebResourceResponse(Stream.Null,403,"Blocked","");};
            core.Navigate("https://media.servicecenter.invalid/index.html");
        }
        catch(WebView2RuntimeNotFoundException){if(!disposed)Content=new TextBlock{Text=L("Для просмотра фото, видео и стикеров нужен бесплатный Microsoft Edge WebView2 Runtime. Ссылка на установку есть в настройках Telegram."),TextWrapping=TextWrapping.Wrap,Margin=new Thickness(20)};}
        catch(Exception ex){if(!disposed)Content=new TextBlock{Text=L(ex.Message),TextWrapping=TextWrapping.Wrap,Margin=new Thickness(20)};}
    }
    public void Dispose()
    {
        if(disposed)return;disposed=true;browser.Dispose();
        if(temporary!=null)try{Directory.Delete(temporary,true);}catch(IOException){}catch(UnauthorizedAccessException){}
    }
}
