# SPDX-License-Identifier: GPL-3.0-only
param([string]$Payload=(Join-Path $PSScriptRoot '../artifacts/Unigram-0.30.0'))
$ErrorActionPreference='Stop'
$root=[IO.Path]::GetFullPath((Join-Path $PSScriptRoot '..'))
$Payload=[IO.Path]::GetFullPath($Payload)
$vswhere=Join-Path ${env:ProgramFiles(x86)} 'Microsoft Visual Studio/Installer/vswhere.exe'
$vs=& $vswhere -latest -products * -requires Microsoft.Component.MSBuild -property installationPath
$compiler=Get-ChildItem (Join-Path $vs 'VC/Tools/MSVC') -Directory | Sort-Object Name -Descending | Select-Object -First 1
$dumpbin=Join-Path $compiler.FullName 'bin/Hostx64/x64/dumpbin.exe'
$pending=[Collections.Generic.Queue[string]]::new()
foreach($name in @('Telegram.exe','Telegram.Native.dll','Telegram.Native.Calls.dll','Telegram.Native.Widgets.dll','tdjson.dll','wallet_engine.dll','Microsoft.Graphics.Canvas.dll')){$pending.Enqueue($name)}
$seen=[Collections.Generic.HashSet[string]]::new([StringComparer]::OrdinalIgnoreCase)
while($pending.Count){
    $name=$pending.Dequeue();if(-not $seen.Add($name)){continue}
    $file=Join-Path $Payload $name
    if(-not (Test-Path -LiteralPath $file)){throw "Missing native dependency: $name"}
    if([Diagnostics.FileVersionInfo]::GetVersionInfo($file).IsDebug){throw "Debug binary in payload: $name"}
    $imports=& $dumpbin /nologo /dependents $file
    if($LASTEXITCODE -ne 0){throw "Cannot inspect binary: $name"}
    foreach($line in $imports){
        if($line -notmatch '^\s+([\w.\-]+\.dll)\s*$'){continue}
        $dependency=$Matches[1]
        if($dependency -match '(?i)(msvcp|vcruntime|ucrtbase)\d*d\.dll$'){throw "Debug CRT imported by $name"}
        if(Test-Path -LiteralPath (Join-Path $Payload $dependency)){$pending.Enqueue($dependency);continue}
        if($dependency -match '^(api-ms-|ext-ms-)' -or (Test-Path -LiteralPath (Join-Path $env:WINDIR "System32/$dependency"))){continue}
        throw "Unresolved dependency $dependency required by $name"
    }
}
$canvas='Microsoft.Graphics.Canvas.dll'
$own=Join-Path $root "src/Win2D/bin/uapx64/release/winrt.dll.uap/$canvas"
if((Get-FileHash -LiteralPath $own).Hash -ne (Get-FileHash -LiteralPath (Join-Path $Payload $canvas)).Hash){throw 'Payload must contain the MIT Win2D source build.'}
foreach($name in @('Unigram-GPL-3.0.txt','Win2D-source-LICENSE.txt','Markdig-LICENSE.txt','SQLitePCLRaw-2.1.11-LICENSE.txt','dotnet-11-LICENSE.txt','tlottie-LICENSE.txt','rust/hashbrown-0.15.5/LICENSE-MIT','rust/foldhash-0.1.5/LICENSE')){if(-not(Test-Path -LiteralPath (Join-Path $Payload "licenses/$name"))){throw "Missing license $name"}}
"PASS Unigram release dependency closure ($($seen.Count) binaries), no Debug CRT, own MIT Win2D and required licenses"
