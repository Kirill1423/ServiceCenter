// SPDX-License-Identifier: GPL-3.0-only
using System.IO;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using ServiceCenter.Telegram.Unigram;

namespace ServiceCenter;

internal static class MaterialFiles
{
    [DllImport("shell32.dll")]
    static extern int SHGetKnownFolderPath(in Guid id,uint flags,IntPtr user,out IntPtr name);
    static string Downloads()
    {
        Guid id=new("374DE290-123F-4565-9164-39C4925E467B");
        if(SHGetKnownFolderPath(id,0,IntPtr.Zero,out var value)==0)
        {
            try{return Marshal.PtrToStringUni(value)!;}finally{Marshal.FreeCoTaskMem(value);}
        }
        return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),"Downloads");
    }
    public static MaterialKind Classify(string name)
    {
        if(!SelectedMaterial.Supported(Path.GetFileName(name)))throw new NotSupportedException(Path.GetFileName(name));
        if(SelectedVideo.Supported(Path.GetFileName(name)))return MaterialKind.Video;
        return Path.GetExtension(name).ToLowerInvariant() switch{
            ".ppt" or ".pptx"=>MaterialKind.Presentation,
            ".pdf"=>MaterialKind.Pdf,
            ".jpg" or ".jpeg" or ".bmp" or ".tif" or ".tiff" or ".png"=>MaterialKind.Picture,
            _=>MaterialKind.Music};
    }
    internal static bool Under(string path,string folder)
    {
        if(string.IsNullOrWhiteSpace(folder))return false;
        var relative=Path.GetRelativePath(folder,path);
        return !Path.IsPathRooted(relative)&&relative!=".."&&!relative.StartsWith(@"..\",StringComparison.Ordinal);
    }
    internal static bool NeedsCopy(string file,string[] roots,string location,string downloads,bool removable)
    {
        if(Under(file,location))return false;
        return removable||!roots.Any(root=>Under(file,root))&&(Under(file,downloads)||Under(file,Path.GetTempPath()));
    }
    static readonly SemaphoreSlim saving=new(1,1);
    static async Task<string> SaveCopy(string source,string location,string name,CancellationToken token)
    {
        await saving.WaitAsync(token);
        try
        {
            Directory.CreateDirectory(location);
            var pending=Path.Combine(location,Guid.NewGuid().ToString("N")+".partial");
            try
            {
                using var input=new FileStream(source,FileMode.Open,FileAccess.Read,FileShare.Read,65536,true);
                if(input.Length==0)throw new InvalidDataException(name);
                using(var output=new FileStream(pending,FileMode.CreateNew,FileAccess.Write,FileShare.None,65536,true))
                    await input.CopyToAsync(output,token);
                string? digest=null;
                for(int index=1;;index++)
                {
                    token.ThrowIfCancellationRequested();
                    string target=Path.Combine(location,index==1?name:Path.GetFileNameWithoutExtension(name)+" ("+index+")"+Path.GetExtension(name));
                    if(!File.Exists(target)&&!Directory.Exists(target))
                    {
                        File.Move(pending,target);
                        return target;
                    }
                    if(!File.Exists(target)||new FileInfo(target).Length!=input.Length)continue;
                    if(digest==null){input.Position=0;digest=Convert.ToHexString(await SHA256.HashDataAsync(input,token));}
                    if(await PresentationLoader.DigestAsync(target,token)==digest)return target;
                }
            }
            finally{if(File.Exists(pending))File.Delete(pending);}
        }
        finally{saving.Release();}
    }
    public static async Task<MaterialItem> Import(string path,string[] roots,string location,string? telegramName,CancellationToken token)
    {
        path=Path.GetFullPath(path);
        var name=telegramName??Path.GetFileName(path);
        if(!SelectedMaterial.Supported(name)||!File.Exists(path))throw new IOException(name);
        var kind=Classify(name);
        var drive=new DriveInfo(Path.GetPathRoot(path)!);
        bool copy=telegramName!=null||NeedsCopy(path,roots,location,Downloads(),drive.DriveType is DriveType.Removable or DriveType.CDRom);
        if(copy)path=await SaveCopy(path,location,name,token);
        return new(){Kind=kind,Title=Path.GetFileNameWithoutExtension(path),Source=path,Copied=copy||Under(path,location)};
    }
}

