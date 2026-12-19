# SPDX-License-Identifier: GPL-3.0-only
param([string]$Version='0.9.0',[string]$Payload='')
$ErrorActionPreference='Stop'
$root=[IO.Path]::GetFullPath((Join-Path $PSScriptRoot '..'))
if(!$Payload){$Payload=Join-Path $root "artifacts/release-$Version/app"}
foreach($file in @('ServiceCenter.exe','ServiceCenter.dll','ServiceCenter.runtimeconfig.json','coreclr.dll','hostfxr.dll','PresentationFramework.dll','LICENSE.txt','SOURCE.txt','THIRD-PARTY-NOTICES.txt','licenses/dotnet-LICENSE.txt','licenses/windowsdesktop-LICENSE.txt','Assets/Icons/Fluent-LICENSE.txt','Assets/Icons/Lucide-LICENSE.txt','Unigram/Telegram.exe','Unigram/Telegram.runtimeconfig.json','Unigram/tdjson.dll','converter/program/soffice.exe','converter/SOURCE.txt')){
    if(!(Test-Path -LiteralPath (Join-Path $Payload $file) -PathType Leaf)){throw "Missing release file: $file"}
}
$actual=[Reflection.AssemblyName]::GetAssemblyName((Join-Path $Payload 'ServiceCenter.dll')).Version.ToString(3)
if([version]$Version -ge [version]'0.10.0' -and !(Test-Path (Join-Path $Payload 'ServiceCenter.Speech.dll'))){throw 'Speech transport assembly is missing'}
if([version]$Version -ge [version]'0.11.0'){foreach($file in @('Microsoft.Web.WebView2.Core.dll','Microsoft.Web.WebView2.Wpf.dll','runtimes/win-x64/native/WebView2Loader.dll','licenses/WebView2-LICENSE.txt','licenses/WebView2-NOTICE.txt')){if(!(Test-Path (Join-Path $Payload $file))){throw "Browser dependency missing: $file"}}}
if([version]$Version -ge [version]'0.19.0'){
    foreach($part in @('converter/program/python.exe','converter/program/uno.py','converter/program/pyuno.pyd')){
        if(!(Test-Path -LiteralPath (Join-Path $Payload $part))){throw "Legacy notes component missing: $part"}
    }
}
if($actual -ne $Version){throw 'Application assembly version differs from release version'}
if([version]$Version -ge [version]'0.30.1' -and !(Test-Path -LiteralPath (Join-Path $Payload 'ServiceCenter.UpdateHost.exe'))){throw 'Missing update host'}
foreach($entry in @(@('ServiceCenter.runtimeconfig.json','Microsoft.WindowsDesktop.App'),@('Unigram/Telegram.runtimeconfig.json','Microsoft.NETCore.App'))){
    $runtime=Get-Content (Join-Path $Payload $entry[0]) -Raw|ConvertFrom-Json
    if($runtime.runtimeOptions.includedFrameworks.name -notcontains $entry[1]){throw 'Runtime is not included in release'}
}
$notice=Get-Content (Join-Path $Payload 'SOURCE.txt') -Raw
if(!$notice.Contains("ServiceCenter-Source-$Version.zip")){throw 'Corresponding source notice names another release'}
$forbidden=Get-ChildItem -LiteralPath $Payload -Recurse -File | Where-Object {$_.Name -match '^state\.json(?:\.|$)|\.session$|\.dpapi$|^secrets\.bin$|^db\.sqlite(?:-|$)' -or $_.FullName -match '[\\/](LocalState|UnigramProbe-[0-9a-f]{32})[\\/]'}
if($forbidden){throw 'Unexpected runtime profile files in release payload'}
"PASS release ${Version}: self-contained WPF and Unigram, converter, icon/component licenses, matching source notice, no runtime profile files"
