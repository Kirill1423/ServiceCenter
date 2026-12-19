// SPDX-License-Identifier: GPL-3.0-only
using System.Diagnostics;
using System.Runtime.InteropServices;
using ServiceCenter.Updates;

// This executable runs from a unique per-user staging folder outside the app being replaced.
internal static class Program
{
    [DllImport("user32.dll", CharSet=CharSet.Unicode)] static extern int MessageBox(IntPtr owner,string text,string title,uint flags);
    static async Task<int> Main(string[] args)
    {
        if(args.Length!=3||!int.TryParse(args[0],out int pid))return 2;
        bool uk=args[2]=="uk";
        string folder=AppContext.BaseDirectory;
        string app=Path.GetFullPath(args[1]);
        if(!Path.GetFileName(app).Equals("ServiceCenter.exe",StringComparison.OrdinalIgnoreCase)||!File.Exists(app))return 2;
        string? setup=null;
        try
        {
            // A failed or cancelled close must never trigger installation.
            try
            {
                using var parent=Process.GetProcessById(pid);
                if(!parent.HasExited&&!string.Equals(parent.MainModule?.FileName,app,StringComparison.OrdinalIgnoreCase))return 3;
                if(!parent.WaitForExit(60000))throw new TimeoutException();
            }
            catch(ArgumentException){} // Already stopped.
            var packet=Path.Combine(folder,"release.signed");
            if(new FileInfo(packet).Length>38000)throw new InvalidDataException();
            var ticket=ReleaseTicket.Read(await File.ReadAllTextAsync(packet));
            setup=Path.Combine(folder,ticket.FileName);
            using(var input=File.Open(setup,FileMode.Open,FileAccess.Read,FileShare.Read))
            {
                await ticket.Verify(input,default);
                string root=Path.GetDirectoryName(app)!;
                var start=new ProcessStartInfo(setup){UseShellExecute=false,WorkingDirectory=folder};
                foreach(var option in new[]{"/SILENT","/SUPPRESSMSGBOXES","/NORESTART","/NOCLOSEAPPLICATIONS","/SP-",
                    "/DIR="+root,"/LANG="+(uk?"ukrainian":"russian"),"/LOG="+Path.Combine(folder,"setup.log")})
                    start.ArgumentList.Add(option);
                using var process=Process.Start(start)??throw new IOException();
                await process.WaitForExitAsync();
                if(process.ExitCode!=0)throw new IOException("Setup · "+process.ExitCode);
                if(FileVersionInfo.GetVersionInfo(app).ProductVersion?.Split('+')[0]!=ticket.Number)
                    throw new InvalidDataException("Version");
            }
            var restart=new ProcessStartInfo(app){UseShellExecute=false,WorkingDirectory=Path.GetDirectoryName(app)!};
            restart.ArgumentList.Add("--after-update");
            Process.Start(restart)?.Dispose();
            File.WriteAllText(Path.Combine(folder,"finished"),ticket.Number);
            return 0;
        }
        catch(Exception e)
        {
            MessageBox(IntPtr.Zero,(uk?"Оновлення не завершено. Перевірте папку та запустіть програму вручну.":"Обновление не завершено. Проверьте папку и запустите программу вручную.")+
                "\n"+folder+"\n"+e.Message,"ServiceCenter",0x10);
            return 1;
        }
        finally
        {
            try{if(setup!=null)File.Delete(setup);}catch(IOException){}catch(UnauthorizedAccessException){}
        }
    }
}
