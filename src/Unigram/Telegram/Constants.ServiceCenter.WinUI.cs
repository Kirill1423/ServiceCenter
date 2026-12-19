// ServiceCenter integration, 2026-12-01. SPDX-License-Identifier: GPL-3.0-only
// API data is read from the host's Windows-user-protected configuration, never embedded in source.
#nullable enable
using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text.Json;

namespace Telegram;

public static partial class Constants
{
    [StructLayout(LayoutKind.Sequential)]private struct ProtectedBlob{public int Length;public IntPtr Data;}
    [LibraryImport("crypt32.dll",SetLastError=true)]private static partial int CryptUnprotectData(ref ProtectedBlob input,IntPtr description,IntPtr entropy,IntPtr reserved,IntPtr prompt,int flags,out ProtectedBlob output);
    [LibraryImport("kernel32.dll")]private static partial IntPtr LocalFree(IntPtr memory);

    static Constants()
    {
        ApiId=0;ApiHash="";AppChannel="";AppReportsId="";AppCenterId="";TextRecognizerModelKey="";UnpackagedUpdatesChatId=0;
        string? folder=Environment.GetEnvironmentVariable("SERVICECENTER_UNIGRAM_CREDENTIALS");
        if(string.IsNullOrWhiteSpace(folder)||!Path.IsPathFullyQualified(folder))return;
        string file=Path.Combine(folder,"client-api.dpapi");if(!File.Exists(file))return;
        ProtectedBlob input=default,output=default;byte[]? plain=null;
        try
        {
            byte[] encrypted=File.ReadAllBytes(file);input=new(){Length=encrypted.Length,Data=Marshal.AllocHGlobal(encrypted.Length)};Marshal.Copy(encrypted,0,input.Data,encrypted.Length);
            if(CryptUnprotectData(ref input,IntPtr.Zero,IntPtr.Zero,IntPtr.Zero,IntPtr.Zero,1,out output)==0)return;
            if(output.Length<=0||output.Length>65536)return;
            plain=new byte[output.Length];Marshal.Copy(output.Data,plain,0,plain.Length);
            using var document=JsonDocument.Parse(plain);
            int id=document.RootElement.GetProperty("ApiId").GetInt32();string? hash=document.RootElement.GetProperty("ApiHash").GetString();
            if(id<=0||hash==null||hash.Length!=32)return;
            foreach(char c in hash)if(!Uri.IsHexDigit(c))return;
            ApiId=id;ApiHash=hash;
        }
        catch(Exception error)when(error is IOException or UnauthorizedAccessException or JsonException or InvalidOperationException or KeyNotFoundException or FormatException){/* The host settings page handles invalid credentials; no secrets in logs. */}
        finally{if(plain!=null)CryptographicOperations.ZeroMemory(plain);if(input.Data!=IntPtr.Zero)Marshal.FreeHGlobal(input.Data);if(output.Data!=IntPtr.Zero)LocalFree(output.Data);}
    }
}
