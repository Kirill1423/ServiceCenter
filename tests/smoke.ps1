param([string]$App=(Join-Path $PSScriptRoot '../artifacts/release-0.9.0/app/ServiceCenter.exe'))
$ErrorActionPreference='Stop'
$appPath=[IO.Path]::GetFullPath($App)
$testData=Join-Path $PSScriptRoot ('../artifacts/smoke-'+[Guid]::NewGuid().ToString('N'))
New-Item -ItemType Directory -Force -Path $testData|Out-Null
@{Schema=1;WindowState='Normal';OutputDevice='__TEST_NO_DISPLAY__';CleanExit=$true}|ConvertTo-Json|Set-Content (Join-Path $testData 'state.json') -Encoding utf8
$env:SERVICECENTER_DATA=$testData
function Launch-TestApp {
    $watch=[Diagnostics.Stopwatch]::StartNew()
    $process=Start-Process -FilePath $appPath -WindowStyle Hidden -PassThru
    if(!$process.WaitForInputIdle(15000)){throw 'App not ready within 15 seconds'}
    do{$process.Refresh();if($process.HasExited){throw 'App exited unexpectedly'};if($process.MainWindowTitle.Contains(' · ')){break};Start-Sleep -Milliseconds 100}while($watch.ElapsedMilliseconds -lt 15000)
    if(!$process.MainWindowTitle.Contains(' · ')){throw 'Main application window did not replace splash'}
    $watch.Stop()
    $process.Refresh()
    if($process.HasExited){throw 'App exited unexpectedly'}
    if(![IO.File]::Exists((Join-Path $testData 'state.json'))){throw 'State not saved at startup'}
    [pscustomobject]@{Process=$process;StartupMs=$watch.ElapsedMilliseconds;WorkingSetBytes=$process.WorkingSet64;PrivateBytes=$process.PrivateMemorySize64}
}
try {
    $first=Launch-TestApp
    $state=Get-Content (Join-Path $testData 'state.json') -Raw|ConvertFrom-Json
    if($state.CleanExit){throw 'Crash marker missing'}
    if([IO.Path]::GetFullPath($first.Process.MainModule.FileName) -ne $appPath){throw 'Unexpected process path'}
    $first.Process.Kill();$first.Process.WaitForExit()
    $second=Launch-TestApp
    if(!$second.Process.CloseMainWindow()){throw 'Unable to close app normally'}
    if(!$second.Process.WaitForExit(10000)){throw 'App did not close'}
    $state=Get-Content (Join-Path $testData 'state.json') -Raw|ConvertFrom-Json
    if(!$state.CleanExit){throw 'Clean close did not persist'}
    [pscustomobject]@{FirstStartMs=$first.StartupMs;RestartMs=$second.StartupMs;WorkingSetBytes=$second.WorkingSetBytes;PrivateBytes=$second.PrivateBytes;CrashRestart='PASS';NormalClose='PASS';Data=$testData}|ConvertTo-Json|Tee-Object -FilePath (Join-Path $PSScriptRoot '..\artifacts\smoke-result.json')
} finally {Remove-Item Env:\SERVICECENTER_DATA -ErrorAction SilentlyContinue}
