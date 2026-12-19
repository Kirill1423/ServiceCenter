using System.Diagnostics;
using System.IO;
using System.Security.Cryptography;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Windows.Data.Pdf;
using Windows.Storage;
using Windows.Storage.Streams;

namespace ServiceCenter;
public static class ImportService
{
    public static string? ConverterPath()
    {
        foreach(var path in new[]{Path.Combine(AppContext.BaseDirectory,"converter","program","soffice.com"),Environment.GetEnvironmentVariable("SERVICECENTER_CONVERTER"),@"C:\Program Files\LibreOffice\program\soffice.com"})if(path!=null&&File.Exists(path))return path;return null;
    }
    public static async Task<string> ConvertPptAsync(string source,string cache,CancellationToken cancellation=default)
    {
        string exe=ConverterPath()??throw new InvalidOperationException("Не найден компонент импорта PPT / Не знайдено компонент імпорту PPT");Directory.CreateDirectory(cache);string job=Path.Combine(cache,Guid.NewGuid().ToString("N"));Directory.CreateDirectory(job);
        var start=new ProcessStartInfo(exe){UseShellExecute=false,CreateNoWindow=true,RedirectStandardOutput=true,RedirectStandardError=true};foreach(string arg in new[]{"-env:UserInstallation="+new Uri(Path.Combine(job,"profile")).AbsoluteUri,"--headless","--norestore","--convert-to","pptx","--outdir",job,Path.GetFullPath(source)})start.ArgumentList.Add(arg);
        using var process=Process.Start(start)??throw new IOException("Conversion did not start");var stdout=process.StandardOutput.ReadToEndAsync();var stderr=process.StandardError.ReadToEndAsync();using var timeout=CancellationTokenSource.CreateLinkedTokenSource(cancellation);timeout.CancelAfter(TimeSpan.FromSeconds(120));try{await process.WaitForExitAsync(timeout.Token);}catch(OperationCanceledException){if(!process.HasExited)process.Kill(true);cancellation.ThrowIfCancellationRequested();throw new IOException("Превышено время импорта PPT / Перевищено час імпорту PPT");}string output=Path.Combine(job,Path.GetFileNameWithoutExtension(source)+".pptx");if(process.ExitCode!=0||!File.Exists(output))throw new IOException("Ошибка импорта PPT: "+await stderr+await stdout);return output;
    }
    public static async Task<PresenterDocument> PdfAsync(string path,CancellationToken cancellation=default)
    {
        var file=await StorageFile.GetFileFromPathAsync(Path.GetFullPath(path));var pdf=await PdfDocument.LoadFromFileAsync(file);var result=new PresenterDocument();
        if(pdf.PageCount>500)throw new InvalidDataException("PDF больше 500 страниц");
        for(uint i=0;i<pdf.PageCount;i++){cancellation.ThrowIfCancellationRequested();using var page=pdf.GetPage(i);using var stream=new InMemoryRandomAccessStream();double ratio=page.Size.Width/page.Size.Height;uint width=1920,height=(uint)Math.Clamp(Math.Round(width/ratio),1,8192);if(width/ratio>8192)width=(uint)Math.Max(1,Math.Round(8192*ratio));await page.RenderToStreamAsync(stream,new PdfPageRenderOptions{DestinationWidth=width,DestinationHeight=height});stream.Seek(0);using var reader=new DataReader(stream.GetInputStreamAt(0));await reader.LoadAsync((uint)stream.Size);var bytes=new byte[(int)stream.Size];reader.ReadBytes(bytes);using var memory=new MemoryStream(bytes);var image=new BitmapImage();image.BeginInit();image.CacheOption=BitmapCacheOption.OnLoad;image.StreamSource=memory;image.EndInit();image.Freeze();var canvas=new Canvas{Width=width,Height=height,Background=Brushes.White};canvas.Children.Add(new Image{Source=image,Width=width,Height=height});result.Slides.Add(canvas);}return result;
    }
}
