# SPDX-License-Identifier: GPL-3.0-only
# Development build only. This does not install or publish ServiceCenter.
[CmdletBinding()]
param([switch]$Native, [switch]$Restore, [ValidateSet('Debug','Release')][string]$Configuration='Debug')
$ErrorActionPreference = 'Stop'
$root = $PSScriptRoot
$source = Join-Path $root 'src/Unigram'
$dotnet = Join-Path $root 'tools/dotnet11/dotnet.exe'
$vswhere = Join-Path ${env:ProgramFiles(x86)} 'Microsoft Visual Studio/Installer/vswhere.exe'
$vs = & $vswhere -latest -products * -requires Microsoft.Component.MSBuild -property installationPath
if (-not $vs) { throw 'Visual Studio Build Tools is required.' }
$msbuild = Join-Path $vs 'MSBuild/Current/Bin/amd64/MSBuild.exe'
$vc = Join-Path $vs 'MSBuild/Microsoft/VC/v180/'
$env:DOTNET_CLI_HOME = Join-Path $root 'tools/cli-home'
$env:DOTNET_CLI_TELEMETRY_OPTOUT = '1'
$env:NUGET_PACKAGES = (Join-Path $root 'tools/packages') + '/'
$env:MSBuildEnableWorkloadResolver = 'false'
$env:PATH = (Split-Path $dotnet) + ';' + $env:PATH
$config = Join-Path $root 'artifacts/music-nuget.config'
$common = @("-p:Configuration=$Configuration", '-p:PublishAot=false', '-p:Platform=x64', "-p:SolutionDir=$source/", '-p:SolutionName=Telegram.WinUI', "-p:NuGetPackageRoot=$env:NUGET_PACKAGES", '-p:Unpackaged=true')
$compiler = Join-Path $root 'tools/unigram-xaml-compiler/XamlCompiler.exe'
if (Test-Path -LiteralPath $compiler) { $common += "-p:XamlCompilerExePath=$compiler" }
function Invoke-Checked([string]$Tool, [string[]]$Arguments) {
    & $Tool @Arguments
    if ($LASTEXITCODE -ne 0) { throw "Build step failed ($LASTEXITCODE): $Tool $($Arguments -join ' ')" }
}
Push-Location $source
try {
    if ($Restore) {
        Invoke-Checked $dotnet (@('restore', 'Telegram/Telegram.WinUI.csproj', '--configfile', $config, '-p:NuGetAudit=false') + $common)
    }
    if ($Native) {
        foreach ($name in @('Telegram.Native', 'Telegram.Native.Calls', 'Telegram.Native.Widgets')) {
            Invoke-Checked $msbuild (@("$name/$name.vcxproj", '-restore', '-p:RestorePackagesConfig=true', "-p:RestoreRepositoryPath=$source/packages", "-p:RestoreConfigFile=$config", '-p:TelegramWinUI=true', '-nodeReuse:false', '-verbosity:quiet') + $common)
        }
    }
    foreach ($tool in @('Telegram.Generators.Cli','Telegram.WinUI.Rewriter')) {
        Invoke-Checked $dotnet @('build', "$tool/$tool.csproj", '--no-restore', '-c', $Configuration, '-p:Platform=AnyCPU', '-v:q')
    }
    Invoke-Checked $dotnet @('build', 'Telegram.Generators/Telegram.Generators.csproj', '--no-restore', '-c', $Configuration, '-p:Platform=x64', '-v:q')
    if ($Configuration -eq 'Release') {
        Invoke-Checked $dotnet @('restore', 'Telegram.Generators.WinRT/Telegram.Generators.WinRT.csproj', '--configfile', $config)
        Invoke-Checked $dotnet @('build', 'Telegram.Generators.WinRT/Telegram.Generators.WinRT.csproj', '--no-restore', '-c', $Configuration, '-p:Platform=x64', '-v:q')
    }
    foreach ($project in @('Telegram.WinUI.Projection/Telegram.WinUI.Projection.csproj', 'Telegram.Native.Projection/Telegram.Native.Projection.csproj', 'Telegram/Telegram.WinUI.csproj')) {
        Invoke-Checked $dotnet (@('build', $project, '--no-restore', '-p:BuildProjectReferences=false', "-p:VCTargetsPath=$vc", '-v:q') + $common)
    }
} finally { Pop-Location }
