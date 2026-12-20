# SPDX-License-Identifier: GPL-3.0-only
param([string]$Dotnet=(Join-Path $PSScriptRoot 'tools/dotnet/dotnet.exe'))
$ErrorActionPreference='Stop'
$env:DOTNET_CLI_HOME=Join-Path $PSScriptRoot 'tools/cli-home'
$env:NUGET_PACKAGES=Join-Path $PSScriptRoot 'tools/packages'
[xml]$project=Get-Content (Join-Path $PSScriptRoot 'src/ServiceCenter.SpeechSender/ServiceCenter.SpeechSender.csproj') -Raw
$version=[string]$project.Project.PropertyGroup.Version
$payload=Join-Path $PSScriptRoot "artifacts/release-$version/speech-sender"
& (Join-Path $PSScriptRoot 'Prepare-SpeechAssets.ps1') -SkipSample
& $Dotnet restore (Join-Path $PSScriptRoot 'src/ServiceCenter.SpeechSender/ServiceCenter.SpeechSender.csproj') -r win-x64 --configfile (Join-Path $PSScriptRoot 'artifacts/music-nuget.config') -p:NuGetAudit=false
if($LASTEXITCODE -ne 0){throw 'Speech sender restore failed'}
& $Dotnet publish (Join-Path $PSScriptRoot 'src/ServiceCenter.SpeechSender/ServiceCenter.SpeechSender.csproj') -r win-x64 -c Release --self-contained true -p:DebugType=None -p:DebugSymbols=false --no-restore -o $payload
if($LASTEXITCODE -ne 0){throw 'Speech sender publish failed'}
$licenses=Join-Path $payload 'licenses';New-Item -ItemType Directory -Force $licenses,(Join-Path $payload 'models')|Out-Null
Copy-Item -LiteralPath (Join-Path $PSScriptRoot 'tools/speech-models/ggml-tiny.bin') -Destination (Join-Path $payload 'models/ggml-tiny.bin') -Force
Copy-Item -LiteralPath (Join-Path $PSScriptRoot 'LICENSE') -Destination (Join-Path $payload 'LICENSE.txt') -Force
Copy-Item -Path (Join-Path $PSScriptRoot 'installer/speech/*') -Destination $licenses -Force
foreach($file in @('NAudio-LICENSE.txt','windows-sdk-LICENSE.rtf','cswinrt-LICENSE.txt')){Copy-Item -LiteralPath (Join-Path $PSScriptRoot "installer/$file") -Destination $licenses -Force}
$runtime=(Get-Content (Join-Path $payload 'ServiceCenter.SpeechSender.runtimeconfig.json') -Raw|ConvertFrom-Json).runtimeOptions.includedFrameworks[0].version
Copy-Item -LiteralPath (Join-Path $env:NUGET_PACKAGES "microsoft.netcore.app.runtime.win-x64/$runtime/LICENSE.TXT") -Destination (Join-Path $licenses 'dotnet-LICENSE.txt') -Force
Copy-Item -LiteralPath (Join-Path $env:NUGET_PACKAGES "microsoft.netcore.app.runtime.win-x64/$runtime/THIRD-PARTY-NOTICES.TXT") -Destination (Join-Path $licenses 'dotnet-THIRD-PARTY-NOTICES.txt') -Force
Copy-Item -LiteralPath (Join-Path $env:NUGET_PACKAGES "microsoft.windowsdesktop.app.runtime.win-x64/$runtime/LICENSE") -Destination (Join-Path $licenses 'windowsdesktop-LICENSE.txt') -Force
# CPU binaries import both the release CRT and VCOMP140 OpenMP runtime.
$vswhere=Join-Path ${env:ProgramFiles(x86)} 'Microsoft Visual Studio/Installer/vswhere.exe'
$vs=& $vswhere -products * -version '[17.0,18.0)' -latest -property installationPath
if(!$vs){throw 'VC++ 2022 redistributable files are required to package the speech sender'}
$redist=Get-ChildItem (Join-Path $vs 'VC/Redist/MSVC') -Directory | Where-Object Name -match '^\d' | Sort-Object Name -Descending | Select-Object -First 1
foreach($kind in @('CRT','OpenMP')){Get-ChildItem (Join-Path $redist.FullName 'x64') -Directory | Where-Object {$_.Name.EndsWith(".$kind")} | ForEach-Object {Copy-Item (Join-Path $_.FullName '*.dll') -Destination $payload -Force}}
if(!(Test-Path (Join-Path $payload 'vcomp140.dll'))){throw 'OpenMP runtime missing from speech payload'}
$deps=Get-Content (Join-Path $payload 'ServiceCenter.SpeechSender.deps.json') -Raw|ConvertFrom-Json
foreach($entry in $deps.libraries.PSObject.Properties | Where-Object {$_.Value.type -eq 'package'}){
    $source=Join-Path $env:NUGET_PACKAGES $entry.Name.ToLowerInvariant();$to=Join-Path $licenses ('nuget/'+$entry.Name.Replace('/','-'));New-Item -ItemType Directory -Force $to|Out-Null
    Get-ChildItem $source -File -Recurse | Where-Object Name -match '^(license|copying|notice|third.party)' | ForEach-Object {$destination=Join-Path $to $_.FullName.Substring($source.Length+1);New-Item -ItemType Directory -Force (Split-Path $destination)|Out-Null;Copy-Item -LiteralPath $_.FullName -Destination $destination -Force}
    Get-ChildItem $source -File -Filter '*.nuspec' | Copy-Item -Destination $to -Force
}
Copy-Item -LiteralPath (Join-Path $PSScriptRoot 'docs/46-update-0315.md') -Destination (Join-Path $payload 'README.md') -Force
$sample=Join-Path $PSScriptRoot 'artifacts/speech-test-jfk.wav'
if(Test-Path $sample){
    $check=[Diagnostics.ProcessStartInfo]::new((Join-Path $payload 'ServiceCenter.SpeechSender.exe'));$check.UseShellExecute=$false;$check.CreateNoWindow=$true;$check.WindowStyle=[Diagnostics.ProcessWindowStyle]::Hidden;$check.ArgumentList.Add('--verify');$check.ArgumentList.Add($sample)
    $probe=[Diagnostics.Process]::Start($check);if(!$probe.WaitForExit(60000)){$probe.Kill($true);throw 'Self-contained speech inference timed out'};if($probe.ExitCode -ne 0){throw 'Self-contained speech inference failed'};$probe.Dispose()
}
$archive=Join-Path $PSScriptRoot "artifacts/ServiceCenter-SpeechSender-$version.zip"
if(Test-Path $archive){Remove-Item -LiteralPath $archive}
[IO.Compression.ZipFile]::CreateFromDirectory($payload,$archive,[IO.Compression.CompressionLevel]::Optimal,$false)
"PASS speech sender archive: $archive"
