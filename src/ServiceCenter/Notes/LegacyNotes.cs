// SPDX-License-Identifier: GPL-3.0-only
using System.Diagnostics;
using System.IO;
using System.Text;
using System.Text.Json;

namespace ServiceCenter;

public static partial class PresentationLoader
{
    static readonly string officePipe="ServiceCenter_"+Guid.NewGuid().ToString("N");

    // Use the same private Impress process as the slide renderer. Only copies may be edited.
    internal static async Task<string[]> LegacyNotesAsync(string path,CancellationToken token,int index=-1,string text="",bool slideText=false)
    {
        string? converter=ImportService.ConverterPath();
        if(converter==null)throw new IOException("LibreOffice");
        await officeGate.WaitAsync(token).ConfigureAwait(false);
        try
        {
            StartOffice(converter);
            return await RunOfficeAsync(converter,path,token,index,text,null,slideText).ConfigureAwait(false);
        }
        finally{officeGate.Release();}
    }

    static async Task<string[]> RunOfficeAsync(string converter,string path,CancellationToken token,int index,string text,string? destination,bool slideText=false)
    {
        string python=Path.Combine(Path.GetDirectoryName(converter)!,"python.exe");
        using var code=new StreamReader(typeof(PresentationLoader).Assembly.GetManifestResourceStream("ServiceCenter.Notes.LegacyNotes.py")!);
        var start=new ProcessStartInfo(python){
            CreateNoWindow=true,UseShellExecute=false,RedirectStandardOutput=true,RedirectStandardError=true,
            RedirectStandardInput=true,StandardInputEncoding=new UTF8Encoding(false)};
        foreach(var arg in new[]{"-I","-B","-c",code.ReadToEnd()})start.ArgumentList.Add(arg);

            using var process=Process.Start(start)??throw new IOException("Impress");
            OfficeJob.Attach(process);
            using var timeout=CancellationTokenSource.CreateLinkedTokenSource(token);
            timeout.CancelAfter(TimeSpan.FromSeconds(90));
            using var cancel=timeout.Token.Register(()=>{
                try{if(!process.HasExited)process.Kill(true);}catch(InvalidOperationException){}catch(System.ComponentModel.Win32Exception){}
                KillOffice();
            });
            var output=process.StandardOutput.ReadToEndAsync();
            var errors=process.StandardError.ReadToEndAsync();
            await process.StandardInput.WriteAsync(JsonSerializer.Serialize(new{pipe=officePipe,path=Path.GetFullPath(path),index,text,output=destination,slideText})).ConfigureAwait(false);
            process.StandardInput.Close();
            await process.WaitForExitAsync().ConfigureAwait(false);
            token.ThrowIfCancellationRequested();
            var json=await output.ConfigureAwait(false);
            await errors.ConfigureAwait(false);
            if(process.ExitCode!=0||timeout.IsCancellationRequested)
                throw new IOException("Не удалось обработать презентацию. / Не вдалося обробити презентацію.");
            return JsonSerializer.Deserialize<string[]>(json)??throw new InvalidDataException();
    }
}
