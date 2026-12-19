// SPDX-License-Identifier: GPL-3.0-only
using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using Microsoft.Win32;
using ServiceCenter.Telegram.Unigram;

namespace ServiceCenter.Telegram;

public static class PresentationFiles
{
    public static string Key(string path)
    {
        var title=Path.GetFileNameWithoutExtension(path).Normalize(NormalizationForm.FormKC);
        title=Regex.Replace(title,@"^\s*\d+[.)]\s+|\s*\(\d+\)\s*$","");
        return TelegramSongs.Normalize(title);
    }

    public static string Digest(string path)
    {
        using var input=File.OpenRead(path);
        return Convert.ToHexString(SHA256.HashData(input));
    }

    public static bool SameFile(string path,string other)
    {
        if(path.Equals(other,StringComparison.OrdinalIgnoreCase))return File.Exists(path);
        return new FileInfo(path).Length==new FileInfo(other).Length&&Digest(path)==Digest(other);
    }

    public static void Validate(string source,string name)
    {
        if(!SelectedPresentation.Supported(name)||string.IsNullOrWhiteSpace(Path.GetFileNameWithoutExtension(name))||
            Regex.IsMatch(name,@"^(con|prn|aux|nul|com\d|lpt\d)\s*\.",RegexOptions.IgnoreCase))
            throw new InvalidDataException("Недопустимое имя презентации.");
        using var input=File.OpenRead(source);
        if(name.EndsWith(".pptx",StringComparison.OrdinalIgnoreCase))
        {
            using var zip=new ZipArchive(input,ZipArchiveMode.Read);
            if(zip.GetEntry("ppt/presentation.xml")==null)throw new InvalidDataException("Вложение не является презентацией PowerPoint.");
        }
        else
        {
            Span<byte> header=stackalloc byte[8];
            if(input.Read(header)!=8 || (name.EndsWith(".pdf",StringComparison.OrdinalIgnoreCase)
                ? !header.StartsWith("%PDF-"u8)
                : !header.SequenceEqual(new byte[]{208,207,17,224,161,177,26,225})))
                throw new InvalidDataException("Содержимое не соответствует формату презентации.");
        }
    }

    // An edited message or a PowerPoint edit must never overwrite a queued or saved copy.
    public static string Cache(string directory,SelectedPresentation item,CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        BridgeProtocol.Create("presentation",Guid.NewGuid(),item);
        string name=item.Name;
        if(name.Length>155)name=Path.GetFileNameWithoutExtension(name)[..145]+Path.GetExtension(name);
        var folder=Path.Combine(directory,"presentations",$"{item.ChatId}_{item.MessageId}");
        Directory.CreateDirectory(folder);
        string dest=Path.Combine(folder,name);
        if(File.Exists(dest))
        {
            if(SameFile(item.LocalFile,dest)){Validate(dest,name);return dest;}
            folder=Path.Combine(folder,Digest(item.LocalFile)[..16]);
            Directory.CreateDirectory(folder);
            dest=Path.Combine(folder,name);
            if(File.Exists(dest)&&SameFile(item.LocalFile,dest)){Validate(dest,name);return dest;}
        }
        return CopyNew(item.LocalFile,folder,name,token);
    }

    public static string SaveCopy(string source,string root,CancellationToken token)
    {
        if(!Directory.Exists(root))throw new DirectoryNotFoundException("Папка библиотеки недоступна.");
        return CopyNew(source,root,Path.GetFileName(source),token);
    }

    static string CopyNew(string source,string folder,string name,CancellationToken token)
    {
        var temp=Path.Combine(folder,".servicecenter-"+Guid.NewGuid().ToString("N")+".tmp");
        try
        {
            token.ThrowIfCancellationRequested();
            File.Copy(source,temp,false);
            Validate(temp,name);
            // Preserve Internet origin so that Office can use its normal Protected View.
            if(OperatingSystem.IsWindows()&&Path.GetPathRoot(Path.GetFullPath(temp)) is {Length:3} volume&&new DriveInfo(volume).DriveFormat=="NTFS")
                File.WriteAllText(temp+":Zone.Identifier","[ZoneTransfer]\r\nZoneId=3\r\n",Encoding.ASCII);
            for(int n=1;n<=999;n++)
            {
                token.ThrowIfCancellationRequested();
                string file=n==1?name:$"{Path.GetFileNameWithoutExtension(name)} ({n}){Path.GetExtension(name)}";
                string dest=Path.Combine(folder,file);
                if(File.Exists(dest)){if(SameFile(temp,dest))return dest;continue;}
                try{File.Move(temp,dest,false);return dest;}
                catch(IOException)when(File.Exists(dest)){if(SameFile(temp,dest))return dest;}
            }
            throw new IOException("Не удалось подобрать свободное имя файла.");
        }
        finally{if(File.Exists(temp))File.Delete(temp);}
    }

    public static string? FindPowerPoint()
    {
        const string app=@"SOFTWARE\Microsoft\Windows\CurrentVersion\App Paths\POWERPNT.EXE";
        foreach(var view in new[]{RegistryView.Registry64,RegistryView.Registry32})
        foreach(var hive in new[]{RegistryHive.LocalMachine,RegistryHive.CurrentUser})
        {
            using var registry=RegistryKey.OpenBaseKey(hive,view);
            using var key=registry.OpenSubKey(app);
            if(key?.GetValue(null) is string value)
            {
                string path=value.Trim('"');
                if(Path.IsPathFullyQualified(path)&&Path.GetFileName(path).Equals("POWERPNT.EXE",StringComparison.OrdinalIgnoreCase)&&File.Exists(path))return path;
            }
        }
        return null;
    }
    public static ProcessStartInfo PowerPointCommand(string path)
    {
        if(!SelectedPresentation.Supported(Path.GetFileName(path),true))throw new InvalidDataException("PowerPoint поддерживает PPT и PPTX.");
        Validate(path,Path.GetFileName(path));
        string exe=FindPowerPoint()??throw new FileNotFoundException("Microsoft PowerPoint не найден на компьютере.");
        var start=new ProcessStartInfo(exe){UseShellExecute=false};
        start.ArgumentList.Add(Path.GetFullPath(path));
        return start;
    }
}
