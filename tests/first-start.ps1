# SPDX-License-Identifier: GPL-3.0-only
param([string]$App=(Join-Path $PSScriptRoot '../artifacts/release-0.32.9/app/ServiceCenter.exe'))
$ErrorActionPreference='Stop'
Add-Type -AssemblyName UIAutomationClient,UIAutomationTypes
$folder=Join-Path $PSScriptRoot ('../artifacts/first-start-'+[Guid]::NewGuid().ToString('N'))
$folder=[IO.Path]::GetFullPath($folder)
$null=New-Item -ItemType Directory -Path $folder
$state=Join-Path $folder 'state.json'
function Wait-TestWindow($process,[bool]$setup){
    $watch=[Diagnostics.Stopwatch]::StartNew()
    do{
        Start-Sleep -Milliseconds 150
        $process.Refresh()
        if($process.HasExited){throw 'Test application stopped early'}
        if($setup -and $process.MainWindowTitle -eq 'SINAI · Первоначальная настройка'){return}
        if(!$setup -and $process.MainWindowTitle -match '^SINAI — Центр служения · \d+\.\d+\.\d+'){return}
    }while($watch.Elapsed.TotalSeconds -lt 70)
    throw "Expected a different window. Current title $($process.MainWindowTitle)"
}
$previous=$env:SERVICECENTER_DATA
$env:SERVICECENTER_DATA=$folder
try{
    $first=Start-Process -FilePath $App -WindowStyle Hidden -PassThru
    Wait-TestWindow $first $true
    if(Test-Path -LiteralPath $state){throw 'Settings were written before confirmation'}
    if(!$first.CloseMainWindow() -or !$first.WaitForExit(15000)){throw 'Cancel failed'}
    if(Test-Path -LiteralPath $state){throw 'Cancel unexpectedly created settings'}
    'PASS first start shows wizard and closing it does not write settings'
    $second=Start-Process -FilePath $App -WindowStyle Hidden -PassThru
    Wait-TestWindow $second $true
    $window=[System.Windows.Automation.AutomationElement]::FromHandle($second.MainWindowHandle)
    $name=[System.Windows.Automation.PropertyCondition]::new([System.Windows.Automation.AutomationElement]::NameProperty,'Пропустить')
    $skip=$window.FindFirst([System.Windows.Automation.TreeScope]::Descendants,$name)
    if(!$skip){throw 'Skip button not found'}
    $skip.GetCurrentPattern([System.Windows.Automation.InvokePattern]::Pattern).Invoke()
    Wait-TestWindow $second $false
    if(!$second.CloseMainWindow() -or !$second.WaitForExit(30000)){throw 'Main window did not close'}
    $saved=Get-Content -LiteralPath $state -Raw|ConvertFrom-Json
    if(!$saved.CleanExit -or !$saved.Standalone -or $saved.AutoSelectOutput -or $saved.OutputDevice){throw 'Incorrect standalone state'}
    'PASS skip starts presenter in preview-only mode'
    $third=Start-Process -FilePath $App -WindowStyle Hidden -PassThru
    Wait-TestWindow $third $false
    if(!$third.CloseMainWindow() -or !$third.WaitForExit(30000)){throw 'Restart did not close'}
    'PASS restart bypasses wizard'
}finally{
    foreach($windowProcess in @($first,$second,$third)){
        if($windowProcess -and !$windowProcess.HasExited){$null=$windowProcess.CloseMainWindow()}
    }
    $env:SERVICECENTER_DATA=$previous
}
