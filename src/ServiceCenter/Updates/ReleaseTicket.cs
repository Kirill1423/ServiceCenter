// SPDX-License-Identifier: GPL-3.0-only
using System.IO;
using System.Security.Cryptography;
using System.Text.Json;
namespace ServiceCenter.Updates;

internal sealed record ReleaseTicket(string Number,bool Preview,long Size,string Sha256,string Ru,string Uk)
{
    internal Version Version=>Version.Parse(Number);
    internal string FileName=>"ServiceCenter-Setup-"+Number+".exe";
    internal string Tag=>"v"+Number;
    internal Uri Url=>new($"https://github.com/{ReleaseIdentity.Repository}/releases/download/{Tag}/{FileName}");
    internal static ReleaseTicket Read(string packet,string key=ReleaseIdentity.PublicKey)
    {
        if(packet.Length>38000)throw new InvalidDataException();
        var pair=packet.Split('.');
        if(pair.Length!=2)throw new InvalidDataException();
        var bytes=Convert.FromBase64String(pair[0]);
        using var rsa=RSA.Create();
        rsa.ImportSubjectPublicKeyInfo(Convert.FromBase64String(key),out _);
        if(!rsa.VerifyData(bytes,Convert.FromBase64String(pair[1]),HashAlgorithmName.SHA256,RSASignaturePadding.Pkcs1))
            throw new CryptographicException("Invalid signature");
        var value=JsonSerializer.Deserialize<ReleaseTicket>(bytes);
        if(value==null||!Version.TryParse(value.Number,out var version)||version.Revision!=-1||version.Build<0||
            version.ToString(3)!=value.Number||value.Size is <1 or >2147483648L||value.Sha256?.Length!=64||
            !value.Sha256.All(Uri.IsHexDigit)||value.Ru is not {Length:>0 and <=4500}||value.Uk is not {Length:>0 and <=4500})
            throw new InvalidDataException();
        return value;
    }
    internal async Task Verify(Stream stream,CancellationToken token)
    {
        if(stream.Length!=Size||!Convert.ToHexString(await SHA256.HashDataAsync(stream,token)).Equals(Sha256,StringComparison.OrdinalIgnoreCase))
            throw new CryptographicException("Invalid SHA-256");
    }
}
