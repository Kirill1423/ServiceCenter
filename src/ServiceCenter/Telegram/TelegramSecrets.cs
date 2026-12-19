using System.IO;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text.Json;

namespace ServiceCenter.Telegram;
public sealed record TelegramCredentials(int ApiId,string ApiHash,string DatabaseKey);

// Windows user-bound protection. Codes, phone numbers and 2FA passwords are never persisted here.
public sealed class TelegramSecrets(string directory)
{
    [StructLayout(LayoutKind.Sequential)]struct Blob{public int Length;public IntPtr Data;}
    [DllImport("crypt32.dll",SetLastError=true,CharSet=CharSet.Unicode)]static extern bool CryptProtectData(ref Blob input,string? description,IntPtr entropy,IntPtr reserved,IntPtr prompt,int flags,out Blob output);
    [DllImport("crypt32.dll",SetLastError=true)]static extern bool CryptUnprotectData(ref Blob input,IntPtr description,IntPtr entropy,IntPtr reserved,IntPtr prompt,int flags,out Blob output);
    [DllImport("kernel32.dll")]static extern IntPtr LocalFree(IntPtr pointer);
    string PathName=>Path.Combine(directory,"credentials.dpapi");
    static byte[] Protect(byte[] bytes,bool encrypt)=>ProtectData(bytes,encrypt,"ServiceCenter Telegram");
    internal static byte[] ProtectData(byte[] bytes,bool encrypt,string description)
    {
        var input=new Blob{Length=bytes.Length,Data=Marshal.AllocHGlobal(bytes.Length)};Blob output=default;
        try
        {
            Marshal.Copy(bytes,0,input.Data,bytes.Length);
            bool ok=encrypt?CryptProtectData(ref input,description,IntPtr.Zero,IntPtr.Zero,IntPtr.Zero,1,out output):CryptUnprotectData(ref input,IntPtr.Zero,IntPtr.Zero,IntPtr.Zero,IntPtr.Zero,1,out output);
            if(!ok)throw new CryptographicException(Marshal.GetLastWin32Error());
            var result=new byte[output.Length];Marshal.Copy(output.Data,result,0,result.Length);return result;
        }
        finally{Marshal.FreeHGlobal(input.Data);if(output.Data!=IntPtr.Zero)LocalFree(output.Data);}
    }
    public TelegramCredentials? Load()=>!File.Exists(PathName)?null:JsonSerializer.Deserialize<TelegramCredentials>(Protect(File.ReadAllBytes(PathName),false));
    public bool ExportClientApi()
    {
        var current=Load();if(current==null)return false;
        // The embedded client receives app API data only, never the old client's database key.
        byte[] bytes=JsonSerializer.SerializeToUtf8Bytes(new{current.ApiId,current.ApiHash});
        string path=Path.Combine(directory,"client-api.dpapi");
        try{File.WriteAllBytes(path+".tmp",Protect(bytes,true));File.Move(path+".tmp",path,true);return true;}
        finally{CryptographicOperations.ZeroMemory(bytes);}
    }
    public void Save(int id,string hash)
    {
        if(id<=0||hash.Length!=32||!hash.All(Uri.IsHexDigit))throw new ArgumentException("Укажите числовой api_id и api_hash из 32 символов с my.telegram.org.");
        Directory.CreateDirectory(directory);var old=Load();
        var bytes=JsonSerializer.SerializeToUtf8Bytes(new TelegramCredentials(id,hash,old?.DatabaseKey??Convert.ToBase64String(RandomNumberGenerator.GetBytes(32))));
        try{File.WriteAllBytes(PathName+".tmp",Protect(bytes,true));File.Move(PathName+".tmp",PathName,true);}finally{CryptographicOperations.ZeroMemory(bytes);}
    }
}
