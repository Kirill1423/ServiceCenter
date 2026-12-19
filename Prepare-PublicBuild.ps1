# SPDX-License-Identifier: GPL-3.0-only
param([Parameter(Mandatory)][string]$Directory)
$ErrorActionPreference='Stop'
$dir=(Resolve-Path -LiteralPath $Directory).Path
if($dir -notlike "$PSScriptRoot\artifacts\release-*\app" -or !(Test-Path "$dir\ServiceCenter.dll")){throw 'Expected isolated build output'}
# Strip machine-specific compiler path prefixes in diagnostics of our local unsigned builds.
# Keep code/data offsets and the source-file portions of the paths intact.
if(-not ('ServiceCenterBuildPaths' -as [type])){
Add-Type -TypeDefinition @'
using System;
using System.Text;
public static class ServiceCenterBuildPaths {
    public static int Clear(byte[] bytes,string value) {
        if(value.Length<8)return 0;
        int count=0;
        foreach(var encoding in new[]{Encoding.UTF8,Encoding.Unicode}) {
            var needle=encoding.GetBytes(value);
            var replacement=encoding.GetBytes(new string('_',encoding.GetByteCount(value)/encoding.GetByteCount("_")));
            if(needle.Length!=replacement.Length)throw new InvalidOperationException();
            var rest=bytes.AsSpan();
            int start;
            while((start=rest.IndexOf(needle.AsSpan()))>=0) {
                replacement.CopyTo(rest.Slice(start,needle.Length));
                rest=rest.Slice(start+needle.Length);
                count++;
            }
        }
        return count;
    }
}
'@
}
$prefixes=foreach($prefix in @($PSScriptRoot,$env:USERPROFILE)){
    $prefix
    $prefix.Replace('\','/')
    $prefix.Replace('\','\\')
}
$targets=@('ServiceCenter.dll','ServiceCenter.Speech.dll')+
    @(Get-ChildItem -LiteralPath "$dir\Unigram" -Filter '*.dll' -File|Where-Object Name -match '^(Telegram(\.Native(\..+)?)?|wallet_engine|tdjson|avcodec-\d+|avdevice-\d+|avfilter-\d+|avformat-\d+|avutil-\d+|dav1d|legacy|libcrypto-.+|libssl-.+|libyuv|lz4|ogg|opus|swresample-\d+|swscale-\d+|zlib1)\.dll$'|ForEach-Object {"Unigram\"+$_.Name})
foreach($target in $targets){
    $file=Join-Path $dir $target
    $content=[IO.File]::ReadAllBytes($file)
    $count=0
    foreach($p in $prefixes){$count+=[ServiceCenterBuildPaths]::Clear($content,$p)}
    if($count){
        if((Get-AuthenticodeSignature -LiteralPath $file).Status -ne 'NotSigned'){throw "Refusing to modify signed $target"}
        [IO.File]::WriteAllBytes($file,$content)
        Write-Output "Normalized build paths in $target ($count)"
    }
}
