# SPDX-License-Identifier: GPL-3.0-only
[CmdletBinding()]
param([string]$Payload=(Join-Path $PSScriptRoot 'artifacts/Unigram-0.30.0'))
$ErrorActionPreference='Stop'
$root=$PSScriptRoot
$env:DOTNET_CLI_HOME=Join-Path $root 'tools/cli-home'
$env:NUGET_PACKAGES=(Join-Path $root 'tools/packages')+'/'
$env:MSBuildEnableWorkloadResolver='false'
$env:DOTNET_CLI_USE_MSBUILD_SERVER='0'
$vswhere=Join-Path ${env:ProgramFiles(x86)} 'Microsoft Visual Studio/Installer/vswhere.exe'
$vs=& $vswhere -latest -products * -requires Microsoft.Component.MSBuild -property installationPath
$vc=Join-Path $vs 'MSBuild/Microsoft/VC/v180/'
$arguments=@('publish',(Join-Path $root 'src/Unigram/Telegram/Telegram.WinUI.csproj'),'--no-restore','-c','Release','-p:Platform=x64','-p:Unpackaged=true','-p:PublishAot=false','-p:BuildProjectReferences=false',"-p:VCTargetsPath=$vc","-p:NuGetPackageRoot=$env:NUGET_PACKAGES","-p:SolutionDir=$root/src/Unigram/",'-p:SolutionName=Telegram.WinUI','-o',$Payload)
$compiler=Join-Path $root 'tools/unigram-xaml-compiler/XamlCompiler.exe'
if(Test-Path -LiteralPath $compiler){$arguments+="-p:XamlCompilerExePath=$compiler"}
& (Join-Path $root 'tools/dotnet11/dotnet.exe') @arguments
if($LASTEXITCODE -ne 0){throw 'Unigram publish failed.'}
& (Join-Path $root 'Prepare-UnigramPayload.ps1') -Payload $Payload
& (Join-Path $root 'tests/unigram-payload-check.ps1') -Payload $Payload
