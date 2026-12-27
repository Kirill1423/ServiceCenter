# SPDX-License-Identifier: GPL-3.0-only
[CmdletBinding()]
param([string]$Version='',[switch]$Public)
$ErrorActionPreference='Stop'
$root=$PSScriptRoot
if(!$Version){[xml]$project=Get-Content (Join-Path $root 'src/ServiceCenter/ServiceCenter.csproj') -Raw;$Version=[string]$project.Project.PropertyGroup.Version}
if($Version -notmatch '^\d+\.\d+\.\d+$'){throw 'Expected a three-part release version.'}
$Public=$Public -or ([version]$Version -ge [version]'0.30.1')
$files=[Collections.Generic.Dictionary[string,string]]::new([StringComparer]::OrdinalIgnoreCase)
function Add-SourceFile([string]$file){
    $absolute=[IO.Path]::GetFullPath($file)
    if(-not $absolute.StartsWith($root+[IO.Path]::DirectorySeparatorChar,[StringComparison]::OrdinalIgnoreCase)){throw 'Source file outside workspace.'}
    if(-not(Test-Path -LiteralPath $absolute -PathType Leaf)){return}
    $relative=$absolute.Substring($root.Length+1).Replace('\','/')
    if($relative -match '(^|/)(\.git|bin|obj|target|node_modules|packages|vcpkg_installed)(/|$)' -or $relative -match '(?i)\.(pdb|dll|exe|lib|winmd|db|sqlite|session|dpapi|dmp)$'){return}
    if($relative -match '^tests/(smoke|check|run|test|[A-Za-z]+Probe)-[0-9a-f]{32}(/|$)'){return}
    if($Public){
        if($relative -match '(?i)(^|/)(\.github|__pycache__|\.vs|\.idea|\.vscode)(/|$)|\.(pfx|p12|key|pem|bak|tmp|pyc|log|user|suo|env)$'){return}
        if($relative -match '^docs/' -and $relative -notmatch '^docs/(39-update-0290|40-update-0300|41-update-0301|42-update-0310|43-update-0311|44-update-0313|45-update-0314|46-update-0315|47-update-0316|48-update-0320|49-update-0321|50-update-0322|51-update-0323|52-update-0324|53-update-0325|54-update-0326|phone-materials|sermon-hints|jarvis-memory|diagnostics|phone-phrases|Public-README)\.md$'){return}
        if($relative -match '^tests/' -and $relative -notmatch '^tests/((Update313Checks|Update311Checks|Update31Checks|Update301Checks|Update30Checks|Update29Checks|Update28Checks|Update27Checks|UnigramHostChecks|UnigramCommandChecks|TelegramChecks)/|[^/]+\.ps1$)'){return}
        if($relative -match '^src/Unigram/Libraries/tdlib/example/' -or $relative -eq 'src/ServiceCenter/Assets/bible.jpg'){return}
        if($relative -notmatch '/' -and $relative -notmatch '^(LICENSE|\.gitignore|SOURCE-BUILD.md|build.ps1|Build-UnigramDev.ps1|Build-Win2DSource.ps1|Package-Source.ps1|Prepare-PublicBuild.ps1|Prepare-SpeechAssets.ps1|Prepare-UnigramPayload.ps1|Publish-Unigram.ps1|Publish-SpeechSender.ps1|Sign-Release.ps1)$'){return}
    }
    $files[$relative]=$absolute
}
foreach($directory in @('src/ServiceCenter','src/ServiceCenter.UpdateHost','src/ServiceCenter.Speech','src/ServiceCenter.SpeechSender','tests','installer','docs','tools/WinUICompilerFix')){
    Get-ChildItem -LiteralPath (Join-Path $root $directory) -Recurse -File | ForEach-Object {Add-SourceFile $_.FullName}
}
foreach($repository in @('src/Unigram','src/Win2D','src/wallet-engine','src/tlottie')){
    $path=Join-Path $root $repository
    if(-not(Test-Path -LiteralPath (Join-Path $path '.git'))){
        Get-ChildItem -LiteralPath $path -Recurse -File | ForEach-Object {Add-SourceFile $_.FullName}
        continue
    }
    $tracked=& git -c core.quotePath=false -C $path ls-files --recurse-submodules
    if($LASTEXITCODE -ne 0){throw "Cannot list source in $repository"}
    foreach($relative in $tracked){Add-SourceFile (Join-Path $path $relative)}
    $untracked=& git -c core.quotePath=false -C $path ls-files --others --exclude-standard
    if($LASTEXITCODE -ne 0){throw "Cannot list additions in $repository"}
    foreach($relative in $untracked){Add-SourceFile (Join-Path $path $relative)}
}
# The TDLib patch also adds source files inside its submodule.
$tdlib=Join-Path $root 'src/Unigram/Libraries/tdlib'
if(Test-Path -LiteralPath (Join-Path $tdlib '.git')){foreach($relative in (& git -c core.quotePath=false -C $tdlib ls-files --others --exclude-standard)){Add-SourceFile (Join-Path $tdlib $relative)}}
Add-SourceFile (Join-Path $root 'src/Unigram/SERVICECENTER-CHANGES.md')
Add-SourceFile (Join-Path $root 'docs/17-unigram-development.md')
foreach($file in Get-ChildItem -LiteralPath $root -File | Where-Object { $_.Extension -in @('.ps1','.md','.sln','.props','.targets') -or $_.Name -eq 'LICENSE' }){Add-SourceFile $file.FullName}
if($Public){
    $files['README.md']=Join-Path $root 'docs/Public-README.md'
    Add-SourceFile (Join-Path $root '.gitignore')
}
$output=Join-Path $root "artifacts/ServiceCenter-Source-$Version.zip"
$archive=[IO.Compression.ZipArchive]::new([IO.File]::Open($output,[IO.FileMode]::Create),[IO.Compression.ZipArchiveMode]::Create)
try{
    foreach($relative in ($files.Keys | Sort-Object)){
        [IO.Compression.ZipFileExtensions]::CreateEntryFromFile($archive,$files[$relative],$relative,[IO.Compression.CompressionLevel]::Fastest)|Out-Null
    }
    $pins=Join-Path $root 'artifacts/unigram-submodule-pins.txt'
    if(-not(Test-Path -LiteralPath $pins)){$pins=Join-Path $root 'source-pins/unigram-submodule-pins.txt'}
    [IO.Compression.ZipFileExtensions]::CreateEntryFromFile($archive,$pins,'source-pins/unigram-submodule-pins.txt')|Out-Null
}finally{$archive.Dispose()}
"Source archive: $($files.Count) files; $output"
Get-FileHash -LiteralPath $output
