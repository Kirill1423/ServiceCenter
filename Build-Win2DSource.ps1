# SPDX-License-Identifier: GPL-3.0-only
[CmdletBinding()]
param([switch]$Restore)
$ErrorActionPreference='Stop'
$root=$PSScriptRoot
$source=Join-Path $root 'src/Win2D'
$vswhere=Join-Path ${env:ProgramFiles(x86)} 'Microsoft Visual Studio/Installer/vswhere.exe'
$vs=& $vswhere -latest -version '[17.0,18.0)' -products * -requires Microsoft.Component.MSBuild -property installationPath
$msbuild=Join-Path $vs 'MSBuild/Current/Bin/amd64/MSBuild.exe'
$sdk='C:/Program Files (x86)/Windows Kits/10'
$sdkVersion='10.0.26100.0'
$compiler=Get-ChildItem (Join-Path $vs 'VC/Tools/MSVC') -Directory | Sort-Object Name -Descending | Select-Object -First 1
$env:PATH=(Join-Path $sdk "bin/$sdkVersion/x64")+';'+(Join-Path $compiler.FullName 'bin/Hostx64/x64')+';'+$env:PATH
$argsList=@('winrt/dll/winrt.dll.uap.vcxproj','-p:Configuration=Release','-p:Platform=x64','-p:PlatformToolset=v143',"-p:WindowsTargetPlatformVersion=$sdkVersion",'-p:ApplicationType=','-p:ApplicationTypeRevision=','-p:AppContainerApplication=false','-p:WindowsAppContainer=false','-p:UseCrtSDKReference=false','-p:TargetPlatformIdentifier=Windows','-p:DeviceType=UAP','-p:WebView2UseWinRT=true',"-p:AbiWinRTSDKReferences=$sdk/UnionMetadata/$sdkVersion/Windows.winmd",'-p:TreatWarningAsError=false','-nodeReuse:false','-verbosity:quiet')
if($Restore){$argsList+=@('-restore','-p:RestorePackagesConfig=true',"-p:RestoreRepositoryPath=$source/packages",("-p:RestoreConfigFile="+(Join-Path $root 'artifacts/music-nuget.config')))}
Push-Location $source
try{& $msbuild @argsList;if($LASTEXITCODE -ne 0){throw 'MIT Win2D source build failed.'}}finally{Pop-Location}
