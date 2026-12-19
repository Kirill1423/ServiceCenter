param([string]$App=(Join-Path $PSScriptRoot '..\artifacts\release-0.9.0\app\ServiceCenter.exe'))
$ErrorActionPreference='Stop'
$pipe='ServiceCenter.ProcessCheck.'+[Guid]::NewGuid().ToString('N')
$child=Start-Process -FilePath ([IO.Path]::GetFullPath($App)) -ArgumentList '--output',$pipe -WindowStyle Hidden -PassThru
try{
    function Connect-OutputCheck {
        $client=[IO.Pipes.NamedPipeClientStream]::new('.',$pipe,[IO.Pipes.PipeDirection]::Out)
        $client.Connect(15000)
        return $client
    }
    $client=Connect-OutputCheck
    $writer=[IO.StreamWriter]::new($client)
    $writer.AutoFlush=$true
    $writer.WriteLine((@{Kind='background';Sequence=1;Color='#113344';Display=@{Device='__TEST_NO_DISPLAY__';X=0;Y=0;Width=400;Height=250;Primary=$false}}|ConvertTo-Json -Compress))
    $writer.Dispose()
    Start-Sleep -Milliseconds 500
    if($child.HasExited){throw 'Output worker exited after operator disconnected'}
    $client=Connect-OutputCheck
    $writer=[IO.StreamWriter]::new($client)
    $writer.AutoFlush=$true
    $writer.WriteLine((@{Kind='background';Sequence=1;Color='#113344'}|ConvertTo-Json -Compress))
    $writer.WriteLine((@{Kind='close';Sequence=2}|ConvertTo-Json -Compress))
    $writer.Dispose()
    if(!$child.WaitForExit(10000)){throw 'Output worker did not close'}
    if($child.ExitCode -ne 0){throw 'Output worker failed'}
    'PASS self-contained output process: launch, IPC, survive disconnect, reconnect, close; no real display assigned'
}finally{if(!$child.HasExited){Stop-Process -Id $child.Id -Force}}

# Reproduce the application-exit bug with a real detached output host.
$data=Join-Path $PSScriptRoot ('..\artifacts\close-check-'+[Guid]::NewGuid().ToString('N'))
$data=[IO.Path]::GetFullPath($data)
New-Item -ItemType Directory -Force -Path $data|Out-Null
@{Schema=1;Mode='editor';WindowState='Normal';OutputDevice='__TEST_NO_DISPLAY__';CleanExit=$true}|ConvertTo-Json|Set-Content (Join-Path $data 'state.json') -Encoding utf8
$pipe='ServiceCenter.Output.'+[Convert]::ToHexString([Security.Cryptography.SHA256]::HashData([Text.Encoding]::UTF8.GetBytes($data))).Substring(0,20)
$child=Start-Process -FilePath ([IO.Path]::GetFullPath($App)) -ArgumentList '--output',$pipe -WindowStyle Hidden -PassThru
$main=$null
try{
    $client=Connect-OutputCheck
    $writer=[IO.StreamWriter]::new($client);$writer.AutoFlush=$true
    $writer.WriteLine((@{Kind='background';Sequence=1;Color='#113344'}|ConvertTo-Json -Compress));$writer.Dispose()
    $previousData=$env:SERVICECENTER_DATA
    $env:SERVICECENTER_DATA=$data
    try{$main=Start-Process -FilePath ([IO.Path]::GetFullPath($App)) -WindowStyle Hidden -PassThru}finally{$env:SERVICECENTER_DATA=$previousData}
    if(!$main.WaitForInputIdle(15000)){throw 'Main application did not become ready'}
    $ready=[Diagnostics.Stopwatch]::StartNew();$closeSent=$false
    while(!$main.HasExited -and $ready.ElapsedMilliseconds -lt 15000){$main.Refresh();if($main.MainWindowTitle.Contains(' · ') -and $main.CloseMainWindow()){$closeSent=$true;break};Start-Sleep -Milliseconds 100}
    if(!$closeSent){throw 'Main application had no closeable window'}
    if(!$main.WaitForExit(10000)){throw 'Main application did not exit'}
    if(!$child.WaitForExit(6000)){throw 'Output process remained after main application closed'}
    if($main.ExitCode -ne 0 -or $child.ExitCode -ne 0){throw 'Application exit failed'}
    $state=Get-Content (Join-Path $data 'state.json') -Raw|ConvertFrom-Json
    if($state.Mode -ne 'presenter' -or !$state.CleanExit){throw 'Removed mode did not migrate or clean state was not saved'}
    'PASS main application close also terminates existing detached output process; old editor mode migrates to presenter'
}finally{if($null -ne $main -and !$main.HasExited){Stop-Process -Id $main.Id -Force};if(!$child.HasExited){Stop-Process -Id $child.Id -Force}}
