# SPDX-License-Identifier: GPL-3.0-only
[CmdletBinding()]
param([string]$Payload=(Join-Path $PSScriptRoot 'artifacts/Unigram-0.32.3'))
$ErrorActionPreference='Stop'
$Payload=[IO.Path]::GetFullPath($Payload)
if(-not $Payload.StartsWith([IO.Path]::GetFullPath($PSScriptRoot)+[IO.Path]::DirectorySeparatorChar,[StringComparison]::OrdinalIgnoreCase)){throw 'Payload must remain in the project.'}
if(-not (Test-Path -LiteralPath (Join-Path $Payload 'Telegram.exe'))){throw 'Publish Unigram first.'}
$source=Join-Path $PSScriptRoot 'src/Unigram'
$packages=Join-Path $PSScriptRoot 'tools/packages'
$vcpkg=Join-Path $source 'vcpkg_installed/x64-windows/x64-windows'
Get-ChildItem (Join-Path $vcpkg 'bin') -Filter '*.dll' | Where-Object Name -ne 'pkgconf-7.dll' | Copy-Item -Destination $Payload -Force
Copy-Item (Join-Path $source 'Libraries/tdjson/x64-windows/*.dll') -Destination $Payload -Force
$win2d=Join-Path $PSScriptRoot 'src/Win2D/bin/uapx64/release/winrt.dll.uap'
foreach($name in @('Microsoft.Graphics.Canvas.dll','Microsoft.Graphics.Canvas.winmd')){
    $file=Join-Path $win2d $name
    if(-not (Test-Path -LiteralPath $file)){throw 'Build MIT Win2D sources with Build-Win2DSource.ps1 before packaging.'}
    Copy-Item -LiteralPath $file -Destination (Join-Path $Payload $name) -Force
}
$vswhere=Join-Path ${env:ProgramFiles(x86)} 'Microsoft Visual Studio/Installer/vswhere.exe'
$vs=& $vswhere -latest -products * -requires Microsoft.Component.MSBuild -property installationPath
$redist=Get-ChildItem (Join-Path $vs 'VC/Redist/MSVC') -Directory | Where-Object Name -match '^\d+\.' | Sort-Object Name -Descending | Select-Object -First 1
$crt=Get-ChildItem (Join-Path $redist.FullName 'x64') -Directory | Where-Object Name -match '\.CRT$' | Select-Object -First 1
Copy-Item (Join-Path $crt.FullName '*.dll') -Destination $Payload -Force
$licenses=Join-Path $Payload 'licenses';New-Item -ItemType Directory -Force $licenses|Out-Null
Copy-Item -LiteralPath (Join-Path $source 'LICENSE') -Destination (Join-Path $licenses 'Unigram-GPL-3.0.txt') -Force
Copy-Item -LiteralPath (Join-Path $source 'SERVICECENTER-CHANGES.md') -Destination $licenses -Force
Copy-Item -LiteralPath (Join-Path $PSScriptRoot 'installer/unigram/Markdig-LICENSE.txt'),(Join-Path $PSScriptRoot 'installer/unigram/SQLitePCLRaw-2.1.11-LICENSE.txt'),(Join-Path $PSScriptRoot 'installer/unigram/Win2D-source-LICENSE.txt') -Destination $licenses -Force
foreach($kind in @('MIT','APACHE')){Copy-Item -LiteralPath (Join-Path $PSScriptRoot "src/wallet-engine/LICENSE-$kind") -Destination (Join-Path $licenses "wallet-engine-LICENSE-$kind.txt") -Force}
Copy-Item -LiteralPath (Join-Path $PSScriptRoot 'src/tlottie/LICENSE') -Destination (Join-Path $licenses 'tlottie-LICENSE.txt') -Force
foreach($directory in Get-ChildItem (Join-Path $vcpkg 'share') -Directory){
    $copyright=Join-Path $directory.FullName 'copyright'
    if(Test-Path -LiteralPath $copyright){$to=Join-Path $licenses ('native/'+$directory.Name);New-Item -ItemType Directory -Force $to|Out-Null;Copy-Item -LiteralPath $copyright -Destination $to -Force}
}
$ids=[Collections.Generic.HashSet[string]]::new([StringComparer]::OrdinalIgnoreCase)
$deps=Get-Content (Join-Path $Payload 'Telegram.deps.json') -Raw|ConvertFrom-Json
foreach($entry in $deps.libraries.PSObject.Properties){if($entry.Value.type -eq 'package'){[void]$ids.Add($entry.Name)}}
foreach($id in @('Microsoft.WindowsAppSDK.Base/2.6.5','Microsoft.WindowsAppSDK.Foundation/2.6.5','Microsoft.WindowsAppSDK.InteractiveExperiences/2.6.5','Microsoft.WindowsAppSDK.WinUI/2.6.5')){[void]$ids.Add($id)}
$missing=[Collections.Generic.List[string]]::new()
foreach($id in $ids){
    $from=Join-Path $packages $id.ToLowerInvariant();$to=Join-Path $licenses ('nuget/'+$id.Replace('/','-'));New-Item -ItemType Directory -Force $to|Out-Null
    $legal=Get-ChildItem -LiteralPath $from -File -Recurse | Where-Object { $_.Name -match '^(license|copying|copyright|notice|third.party|eula)' -and $_.Extension -notin @('.dll','.pdb','.winmd') }
    foreach($file in $legal){$relative=$file.FullName.Substring($from.Length).TrimStart('\','/');$destination=Join-Path $to $relative;New-Item -ItemType Directory -Force (Split-Path $destination)|Out-Null;Copy-Item -LiteralPath $file.FullName -Destination $destination -Force}
    Get-ChildItem -LiteralPath $from -Filter '*.nuspec' -File | Copy-Item -Destination $to -Force
    if(-not $legal){$missing.Add($id)}
}
$runtime=Join-Path $packages 'microsoft.netcore.app.runtime.win-x64/11.0.0'
Copy-Item -LiteralPath (Join-Path $runtime 'LICENSE.TXT') -Destination (Join-Path $licenses 'dotnet-11-LICENSE.txt') -Force
Copy-Item -LiteralPath (Join-Path $runtime 'THIRD-PARTY-NOTICES.TXT') -Destination (Join-Path $licenses 'dotnet-11-THIRD-PARTY-NOTICES.txt') -Force
if(Test-Path -LiteralPath (Join-Path $source '.git')){
    $tracked=& git -C $source ls-files --recurse-submodules
    if($LASTEXITCODE -ne 0){throw 'Cannot enumerate upstream license files.'}
}else{
    # The corresponding source ZIP intentionally omits Git metadata.
    $tracked=Get-ChildItem -LiteralPath $source -Recurse -File | Where-Object FullName -notmatch '[\\/](bin|obj|target|vcpkg_installed|packages)[\\/]' | ForEach-Object {$_.FullName.Substring($source.Length+1).Replace('\','/')}
}
foreach($relative in $tracked | Where-Object { [IO.Path]::GetFileName($_) -match '(?i)(license|copying|copyright|notice)' -and [IO.Path]::GetExtension($_) -notin @('.cpp','.h','.cs','.py','.cmake','.png','.svg') }){
    $file=Join-Path $source $relative
    if(Test-Path -LiteralPath $file -PathType Leaf){$to=Join-Path $licenses ('upstream/'+$relative);New-Item -ItemType Directory -Force (Split-Path $to)|Out-Null;Copy-Item -LiteralPath $file -Destination $to -Force}
}
$missing | Set-Content (Join-Path $PSScriptRoot 'artifacts/unigram-license-review.txt')
$registry=Join-Path $env:USERPROFILE '.cargo/registry/src'
foreach($lock in @((Join-Path $PSScriptRoot 'src/wallet-engine/Cargo.lock'),(Join-Path $PSScriptRoot 'src/tlottie/Cargo.lock'),(Join-Path $source 'Libraries/nova-safe/Cargo.lock'))){
    $content=Get-Content -LiteralPath $lock -Raw
    foreach($package in [regex]::Matches($content,'(?m)^\[\[package\]\]\r?\nname = "([^"]+)"\r?\nversion = "([^"]+)"')){
        $name=$package.Groups[1].Value+'-'+$package.Groups[2].Value
        foreach($index in Get-ChildItem -LiteralPath $registry -Directory){
            $directory=Join-Path $index.FullName $name
            if(-not(Test-Path -LiteralPath $directory)){continue}
            $to=Join-Path $licenses ('rust/'+$name);New-Item -ItemType Directory -Force $to|Out-Null
            Get-ChildItem -LiteralPath $directory -File | Where-Object Name -match '^(LICENSE|COPYING|NOTICE|COPYRIGHT)' | Copy-Item -Destination $to -Force
            Copy-Item -LiteralPath (Join-Path $directory 'Cargo.toml') -Destination $to -Force
        }
    }
}
if((Split-Path $Payload -Leaf) -eq 'Unigram' -and (Split-Path (Split-Path $Payload) -Leaf) -eq 'app'){
    & (Join-Path $PSScriptRoot 'Prepare-PublicBuild.ps1') -Directory (Split-Path $Payload)
}
Write-Output "Unigram payload prepared; packages without embedded license files: $($missing -join ', ')"
