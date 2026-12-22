param([string]$Dotnet = "$PSScriptRoot\tools\dotnet\dotnet.exe",[string]$Iscc = "$PSScriptRoot\tools\inno\ISCC.exe",[switch]$PackageOnly,[string[]]$Only,[switch]$ListChecks)
$ErrorActionPreference='Stop'
$env:DOTNET_CLI_HOME=Join-Path $PSScriptRoot 'tools\cli-home'
$env:NUGET_PACKAGES=Join-Path $PSScriptRoot 'tools\packages'
$env:DOTNET_CLI_TELEMETRY_OPTOUT='1'
$nugetConfig=Join-Path $PSScriptRoot 'artifacts/music-nuget.config'
[xml]$project=Get-Content (Join-Path $PSScriptRoot 'src/ServiceCenter/ServiceCenter.csproj') -Raw
$Version=[string]$project.Project.PropertyGroup.Version
if($Version -notmatch '^\d+\.\d+\.\d+$'){throw 'Invalid application release version.'}
$release=Join-Path $PSScriptRoot "artifacts/release-$Version"
$app=Join-Path $release 'app'
if(!$Only -and !$ListChecks){New-Item -ItemType Directory -Force -Path $app|Out-Null}
if($PackageOnly -and ($ListChecks -or $PSBoundParameters.ContainsKey('Only'))){throw 'Conflicting build options'}
if(!$PackageOnly){
    $env:SERVICECENTER_CONVERTER=Join-Path $PSScriptRoot 'tools/libreoffice/program/soffice.com'

    $suites=@('StateChecks','WpfChecks','LibraryChecks','Stage4Checks','BibleChecks','MusicChecks','TelegramChecks','WorkspaceChecks','DesignChecks','QueueChecks','PresenterChecks','PolishChecks','UnigramBridgeChecks','UnigramCommandChecks','SpeechChecks','Update12Checks','Update13Checks','Update14Checks','Update15Checks','Update16Checks','Update17Checks','Update18Checks','Update19Checks','Update20Checks','Update21Checks','Update22Checks','Update23Checks','Update24Checks','Update25Checks','Update26Checks','Update27Checks','Update28Checks','Update29Checks','Update30Checks','Update301Checks','Update31Checks','Update311Checks','Update313Checks')
    if($ListChecks){return $suites}
    if($PSBoundParameters.ContainsKey('Only')){
        if(!$Only -or @($Only | Where-Object {$_ -notin $suites}).Count){throw 'Unknown or empty test selection'}
        $suites=@($suites | Where-Object {$_ -in $Only})
    }
    if(!$Only -or 'SpeechChecks' -in $suites -or 'Update313Checks' -in $suites){& (Join-Path $PSScriptRoot 'Prepare-SpeechAssets.ps1')}
    foreach($check in $suites){
        Write-Output "Checking $check"
        if(!(Test-Path "$PSScriptRoot/tests/$check/$check.csproj") -and (Test-Path "$PSScriptRoot/source-pins/unigram-submodule-pins.txt")){continue}
        & $Dotnet restore "$PSScriptRoot/tests/$check/$check.csproj" --configfile $nugetConfig -p:NuGetAudit=false
        if($LASTEXITCODE -ne 0){throw "$check restore failed"}
        & $Dotnet run --project "$PSScriptRoot/tests/$check/$check.csproj" -c Release --no-restore
        if($LASTEXITCODE -ne 0){throw "$check failed"}
    }
}
if($Only){return}
& $Dotnet restore "$PSScriptRoot\src\ServiceCenter\ServiceCenter.csproj" -r win-x64 --configfile $nugetConfig -p:NuGetAudit=false
if($LASTEXITCODE -ne 0){throw 'Publish restore failed'}
& $Dotnet publish "$PSScriptRoot\src\ServiceCenter\ServiceCenter.csproj" --no-restore -c Release -r win-x64 --self-contained true -o $app
if($LASTEXITCODE -ne 0){throw 'Publish failed'}
$helper=Join-Path $PSScriptRoot 'src/ServiceCenter.UpdateHost/ServiceCenter.UpdateHost.csproj'
& $Dotnet restore $helper --configfile $nugetConfig -p:NuGetAudit=false
if($LASTEXITCODE -ne 0){throw 'Update host restore failed'}
& $Dotnet publish $helper --no-restore -c Release -o "$release/updater"
if($LASTEXITCODE -ne 0){throw 'Update host build failed'}
Copy-Item -LiteralPath "$release/updater/ServiceCenter.UpdateHost.exe" -Destination $app -Force
& "$PSScriptRoot\tests\output-process-check.ps1" -App (Join-Path $app 'ServiceCenter.exe')
$licenseDir=Join-Path $app 'licenses'
New-Item -ItemType Directory -Force -Path $licenseDir|Out-Null
Copy-Item -LiteralPath "$PSScriptRoot\installer\NAudio-LICENSE.txt","$PSScriptRoot\installer\NVorbis-LICENSE.txt" -Destination (Join-Path $app 'licenses') -Force
foreach($license in @('TDLib-LICENSE.txt','OpenSSL-LICENSE.txt','zlib-LICENSE.txt','WebView2-LICENSE.txt','WebView2-NOTICE.txt','lottie-LICENSE.txt')){Copy-Item -LiteralPath "$PSScriptRoot\installer\$license" -Destination $licenseDir -Force}
# App-local VC++ runtime is also required by TDLib; preserve the converter's copy.
Copy-Item -Path "$PSScriptRoot\tools\libreoffice\System64\*.dll" -Destination $app -Force
$runtimeVersion=(Get-Content (Join-Path $app 'ServiceCenter.runtimeconfig.json') -Raw|ConvertFrom-Json).runtimeOptions.includedFrameworks[0].version
Copy-Item -LiteralPath "$env:NUGET_PACKAGES\microsoft.netcore.app.runtime.win-x64\$runtimeVersion\LICENSE.TXT" -Destination "$licenseDir\dotnet-LICENSE.txt"
Copy-Item -LiteralPath "$env:NUGET_PACKAGES\microsoft.netcore.app.runtime.win-x64\$runtimeVersion\THIRD-PARTY-NOTICES.TXT" -Destination "$licenseDir\dotnet-THIRD-PARTY-NOTICES.txt"
Copy-Item -LiteralPath "$env:NUGET_PACKAGES\microsoft.windowsdesktop.app.runtime.win-x64\$runtimeVersion\LICENSE" -Destination "$licenseDir\windowsdesktop-LICENSE.txt"
Copy-Item -LiteralPath (Join-Path (Split-Path $Iscc) 'license.txt') -Destination "$licenseDir\inno-LICENSE.txt"
Copy-Item -LiteralPath "$PSScriptRoot\installer\sqlite-MIT.txt" -Destination "$licenseDir\sqlite-MIT.txt"
Copy-Item -LiteralPath "$PSScriptRoot\installer\sqlitepcl-LICENSE.txt" -Destination "$licenseDir\sqlitepcl-LICENSE.txt"
Copy-Item -LiteralPath "$PSScriptRoot\installer\cswinrt-LICENSE.txt" -Destination "$licenseDir\cswinrt-LICENSE.txt"
Copy-Item -LiteralPath "$PSScriptRoot\installer\windows-sdk-LICENSE.rtf" -Destination "$licenseDir\windows-sdk-LICENSE.rtf"
$converter=Join-Path $app 'converter'
New-Item -ItemType Directory -Force -Path $converter|Out-Null
foreach($part in @('program','share','presets','readmes')){Copy-Item -LiteralPath "$PSScriptRoot\tools\libreoffice\$part" -Destination $converter -Recurse -Force}
foreach($part in @('LICENSE.html','license.txt','NOTICE','CREDITS.fodt')){Copy-Item -LiteralPath "$PSScriptRoot\tools\libreoffice\$part" -Destination $converter -Force}
Copy-Item -Path "$PSScriptRoot\tools\libreoffice\System64\*.dll" -Destination "$converter\program" -Force
New-Item -ItemType Directory -Force -Path "$converter\help"|Out-Null
foreach($part in @('idxcaption.xsl','idxcontent.xsl')){Copy-Item -LiteralPath "$PSScriptRoot\tools\libreoffice\help\$part" -Destination "$converter\help" -Force}
Copy-Item -LiteralPath "$PSScriptRoot\installer\converter-SOURCE.txt" -Destination "$converter\SOURCE.txt" -Force
Copy-Item -LiteralPath "$PSScriptRoot\installer\THIRD-PARTY-NOTICES.txt" -Destination (Join-Path $app 'THIRD-PARTY-NOTICES.txt')
# 0.30.0 includes private history and parallel assistant tasks.
$unigram=Join-Path $PSScriptRoot 'artifacts/Unigram-0.32.3'
$unigramDestination=Join-Path $app 'Unigram'
New-Item -ItemType Directory -Force $unigramDestination|Out-Null
Copy-Item -Path (Join-Path $unigram '*') -Destination $unigramDestination -Recurse -Force
& "$PSScriptRoot\Prepare-UnigramPayload.ps1" -Payload $unigramDestination
& "$PSScriptRoot\tests\unigram-payload-check.ps1" -Payload $unigramDestination
Copy-Item -LiteralPath (Join-Path $PSScriptRoot 'LICENSE') -Destination (Join-Path $app 'LICENSE.txt') -Force
Copy-Item -LiteralPath (Join-Path $PSScriptRoot 'installer/SOURCE.txt') -Destination (Join-Path $app 'SOURCE.txt') -Force
& (Join-Path $PSScriptRoot 'tests/release-payload-check.ps1') -Version $Version -Payload $app
& $Iscc /Q "/DAppVersion=$Version" "/DAppPayload=$app" "$PSScriptRoot\installer\ServiceCenter.iss"
if($LASTEXITCODE -ne 0){throw 'Installer failed'}
# Local fallback if the previous release was published outside the release script.
$cleanup=Join-Path $PSScriptRoot 'Clean-LocalReleases.ps1'
if((Test-Path -LiteralPath $cleanup) -and @(Get-ChildItem -LiteralPath (Join-Path $PSScriptRoot 'artifacts') -File -Filter 'ServiceCenter-Setup-*.exe').Count -gt 2){
    try{& $cleanup -Apply -ProtectBuild $Version}
    catch{Write-Warning "Release cleanup skipped: $($_.Exception.Message)"}
    $global:LASTEXITCODE=0
}
