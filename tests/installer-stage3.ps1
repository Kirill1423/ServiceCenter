param([string]$Version='0.9.0',[string]$Payload='',[string]$BaselineSetup='')
$ErrorActionPreference='Stop'
$workspace=[IO.Path]::GetFullPath((Join-Path $PSScriptRoot '..'))
if($Version -notmatch '^\d+\.\d+\.\d+$'){throw 'Invalid release version'}
if(!$Payload){$Payload=Join-Path $workspace "artifacts/release-$Version/app"}
$Payload=[IO.Path]::GetFullPath($Payload)
$target=[IO.Path]::GetFullPath((Join-Path $workspace ('artifacts\install-'+$Version+'-'+[Guid]::NewGuid().ToString('N'))))
if(!$target.StartsWith($workspace+'\',[StringComparison]::OrdinalIgnoreCase)){throw 'Unsafe installation target'}
$setup=Join-Path $workspace ('artifacts\ServiceCenter-Test-Setup-'+$Version+'.exe')
$data=Join-Path $workspace ('artifacts\upgrade-data-'+[Guid]::NewGuid().ToString('N'))
New-Item -ItemType Directory -Force -Path $data|Out-Null
$song=Join-Path $data 'missing-song.pptx';$track=Join-Path $data 'missing-accompaniment.wav';$queueId=[Guid]::NewGuid().ToString()
$tracks=@{};$tracks[$song]=$track
$video=Join-Path $data 'missing-clip.mp4'
$link='https://www.youtube.com/watch?v=M7lc1UVf-VE'
$linkId=[Guid]::NewGuid().ToString()
$linkTracks=@{};$linkTracks[$song]=$link
@{Schema=1;Language='uk';Theme='light';FontSize=18;NotesHeight=160;NotesFontSize=22;CacheLimitMb=512;PrepareLibrary=$false;CleanExit=$true;Categories=@(@{Id=$queueId;Name="Music";Color=3;Icon=2});Materials=@(@{Kind=7;Title="Test";Body="Saved note";Pinned=$true;Folders=@($queueId)});WindowState='Normal';OutputDevice='__TEST_NO_DISPLAY__';OutputColor='#123456';BibleFont='Georgia';BibleFontSize=76;BibleTextColor='#ABCDEF';ComparisonPrimary=$false;ComparisonPort=47642;MusicRepeat='all';MusicShuffle=$true;BibleSecondary='comparison-test';VideoPlaylist=@($video);MusicPlaylists=@(@{Id=$linkId;Name="Музыка";Tracks=@($video,$link)});MusicPlaylistId=$linkId;VideoIndex=0;SongQueue=@($song);SongTracks=$tracks;SavedQueueId=$queueId;SavedQueues=@(@{Id=$queueId;Name='Сохранённое служение';Songs=@($song);Tracks=$tracks},@{Id=$linkId;Name="Ссылка";Songs=@($song);Tracks=$linkTracks});ClearKey='Escape';TelegramAutoConnect=$false}|ConvertTo-Json -Depth 8|Set-Content (Join-Path $data 'state.json') -Encoding utf8
$session=Join-Path $data 'telegram/session-retention.txt';New-Item (Split-Path $session) -ItemType Directory -Force|Out-Null
[Guid]::NewGuid().ToString()|Set-Content $session
$sessionHash=(Get-FileHash $session).Hash
if([version]$Version -ge [version]'0.30.0'){
    $journal=Join-Path $data 'jarvis.dpapi'
    $sample=[Text.Encoding]::UTF8.GetBytes('{"Revision":3,"Messages":[{"Id":"31ef1217-860f-45f9-96cc-79327465970d","Text":"Preview","Mine":true}],"Notes":[]}')
    [IO.File]::WriteAllBytes($journal,[Security.Cryptography.ProtectedData]::Protect($sample,$null,[Security.Cryptography.DataProtectionScope]::CurrentUser))
    $journalHash=(Get-FileHash $journal).Hash
}
if([version]$Version -ge [version]'0.28.0'){
    $oldState=Get-Content (Join-Path $data 'state.json') -Raw|ConvertFrom-Json -AsHashtable
    $plan=[Guid]::NewGuid().ToString()
    $step=[Guid]::NewGuid().ToString()
    $oldState.Plans=@(@{Id=$plan;Name='Service';Current=$step;Steps=@(@{Id=$step;Title='Reading';Note='Operator';Done=$true;Items=@()})})
    $oldState.ActivePlan=$plan
    $oldState.PlanMode=$true
    if([version]$Version -ge [version]'0.29.0'){$oldState.AssistantModel='qwen3:1.7b'}
    $oldState|ConvertTo-Json -Depth 10|Set-Content (Join-Path $data 'state.json') -Encoding utf8
}
$before=(Get-FileHash (Join-Path $data 'state.json')).Hash
if(!$BaselineSetup){
    $previous=Get-ChildItem -LiteralPath (Join-Path $workspace 'artifacts') -File -Filter 'ServiceCenter-Test-Setup-*.exe' |
        Where-Object {$_.BaseName -match '^ServiceCenter-Test-Setup-(\d+\.\d+\.\d+)$' -and [version]$Matches[1] -lt [version]$Version} |
        Sort-Object {[version]($_.BaseName -replace '^ServiceCenter-Test-Setup-','')} -Descending | Select-Object -First 1
    if($previous){$BaselineSetup=$previous.FullName}
}
if($BaselineSetup -and (Test-Path -LiteralPath $BaselineSetup)){
    $baseline=Start-Process -FilePath $BaselineSetup -ArgumentList '/VERYSILENT','/SUPPRESSMSGBOXES','/NORESTART',('/DIR='+$target),'/NOICONS' -WindowStyle Hidden -Wait -PassThru
    if($baseline.ExitCode -ne 0){throw 'Baseline installer failed'}
    $baselineVersion=[Diagnostics.FileVersionInfo]::GetVersionInfo((Join-Path $target 'ServiceCenter.exe')).ProductVersion.Split('+')[0]
    if([version]$baselineVersion -ge [version]$Version){throw 'Unexpected baseline version'}
    "PASS isolated $baselineVersion baseline installed before upgrade"
}
$legacyFiles=@{}
function Get-DiagnosticFiles {
    if(Test-Path -LiteralPath $target){
        Get-ChildItem -LiteralPath $target -Recurse -File -Force | Where-Object {$_.Name -match '(^\.~lock\.|\.(dmp|pdb|pyc|session|pfx|dpapi|bak|tmp)$)'}
    }
}
function Get-DiagnosticStamp($item){
    "$($item.CreationTimeUtc.Ticks)-$($item.LastWriteTimeUtc.Ticks)-$((Get-FileHash -LiteralPath $item.FullName).Hash)"
}
# Older local installers left diagnostics behind. Verify they have not been
# replaced, and reject every new diagnostic file, including on a clean install.
if([version]$Version -ge [version]'0.30.1'){
    foreach($item in Get-DiagnosticFiles){$legacyFiles[$item.FullName]=Get-DiagnosticStamp $item}
}
for($i=0;$i -lt 2;$i++){
    $p=Start-Process -FilePath $setup -ArgumentList '/VERYSILENT','/SUPPRESSMSGBOXES','/NORESTART',('/DIR='+$target),'/NOICONS' -WindowStyle Hidden -Wait -PassThru
    if($p.ExitCode -ne 0){throw 'Install or reinstall failed'}
}
if($before -ne (Get-FileHash (Join-Path $data 'state.json')).Hash){throw 'Setup modified user settings'}
if((Get-FileHash (Join-Path $target 'ServiceCenter.dll')).Hash -ne (Get-FileHash (Join-Path $Payload 'ServiceCenter.dll')).Hash){throw 'Installed code differs'}
if([Diagnostics.FileVersionInfo]::GetVersionInfo((Join-Path $target 'ServiceCenter.exe')).ProductVersion -notmatch ('^'+[regex]::Escape($Version)+'(?:\+|$)')){throw 'Installed version differs'}
if([version]$Version -ge [version]'0.30.1'){
    foreach($item in Get-DiagnosticFiles){
        if($legacyFiles[$item.FullName] -ne (Get-DiagnosticStamp $item)){throw "Setup added or replaced diagnostic file $($item.Name)"}
    }
    if(!(Test-Path (Join-Path $target 'ServiceCenter.UpdateHost.exe'))){throw 'Missing update helper'}
    "PASS installed update helper, no new private or temporary files ($($legacyFiles.Count) inherited)"
}
$env:SERVICECENTER_DATA=$data
try{
    $p=Start-Process -FilePath (Join-Path $target 'ServiceCenter.exe') -WindowStyle Hidden -PassThru
    if(!$p.WaitForInputIdle(15000)){throw 'Installed application did not start'}
    $ready=[Diagnostics.Stopwatch]::StartNew();$closeSent=$false
    while(!$p.HasExited -and $ready.ElapsedMilliseconds -lt 60000){$p.Refresh();if($p.MainWindowTitle.Contains($Version) -and $p.CloseMainWindow()){$closeSent=$true;break};Start-Sleep -Milliseconds 100}
    "Installed window reached in $($ready.ElapsedMilliseconds) ms"
    if(!$closeSent -or !$p.WaitForExit(10000)){throw 'Installed application did not close normally'}
}finally{Remove-Item Env:\SERVICECENTER_DATA -ErrorAction SilentlyContinue}
$restored=Get-Content (Join-Path $data 'state.json') -Raw|ConvertFrom-Json
if($restored.Language -ne 'uk' -or $restored.Theme -ne 'light' -or $restored.FontSize -ne 18){throw 'Old settings not retained'}
if([version]$Version -ge [version]'0.19.0' -and ($restored.NotesHeight -ne 160 -or $restored.NotesFontSize -ne 22)){throw 'Speaker notes settings not retained'}
if([version]$Version -ge [version]'0.20.0' -and ($restored.CacheLimitMb -ne 512 -or $restored.PrepareLibrary -ne $false)){throw 'Cache settings not retained'}
if([version]$Version -ge [version]'0.21.0' -and ($restored.Categories[0].Color -ne 3 -or $restored.Materials[0].Body -ne 'Saved note' -or !$restored.Materials[0].Pinned -or $restored.Materials[0].Folders[0] -ne $queueId)){throw 'Material folder, pin or note not retained'}
if([version]$Version -ge [version]'0.28.0'){
    if(!$restored.PlanMode -or $restored.ActivePlan -ne $plan -or $restored.Plans[0].Current -ne $step -or !$restored.Plans[0].Steps[0].Done -or $restored.Plans[0].Steps[0].Note -ne 'Operator'){throw 'Existing plan or operator progress lost on upgrade'}
    if($restored.ServiceActive -or !$restored.CleanExit -or $restored.ServicePreview -or $restored.ServiceSlideCount){throw 'Unexpected recovery marker on ordinary close'}
    'PASS 0.27 service plan, notes and progress retained, service protection remains opt-in'
}elseif([version]$Version -ge [version]'0.27.0'){
    if($restored.PlanMode -or $restored.ActivePlan -or $null -eq $restored.Plans -or $restored.Plans.Count -ne 0){throw 'Upgrade must keep the song queue and start with no service plans'}
    'PASS existing song queue remains the default view without creating a plan'
}
if([version]$Version -ge [version]'0.29.0'){
    if($restored.AssistantModel -ne 'qwen3:1.7b'){throw 'Changed local assistant model during upgrade'}
    'PASS existing assistant model retained without a download or automatic model switch'
}
if([version]$Version -ge [version]'0.26.0'){
    if(!(Test-Path (Join-Path $data 'library.db'))){throw 'Library missing after upgrade'}
    if(Test-Path (Join-Path $data 'library-review/review.db')){throw 'Maintenance ran before the operator requested it'}
    'PASS library available after upgrade, maintenance remains manual'
}
if([version]$Version -ge [version]'0.25.0'){
    if($restored.ComparisonPrimary -ne $false -or $restored.ComparisonPort -ne 47642 -or $restored.SendPairedSongs -ne $true -or $restored.IncomingFolder){throw 'Unexpected transfer defaults on upgrade'}
    if((Get-Content (Join-Path $data 'state.json') -Raw).Contains('SCCP1-')){throw 'Transfer code persisted'}
    'PASS existing second computer role, transfer defaults and empty offline session'
}
if([version]$Version -ge [version]'0.24.0'){
    $hallTemplate=$restored.SongTemplates | Where-Object Id -eq $restored.HallTemplate
    $keyTemplate=$restored.SongTemplates | Where-Object Id -eq $restored.KeyTemplate
    if($restored.SongTemplates.Count -lt 2 -or !$hallTemplate -or !$keyTemplate -or $hallTemplate.Key -or !$keyTemplate.Key -or $hallTemplate.Id -eq $keyTemplate.Id){throw 'Song templates not initialized'}
    'PASS hall and chroma templates available after upgrade'
}
if([version]$Version -ge [version]'0.23.0'){
    $profile=$restored.ProjectionProfiles | Where-Object Id -eq $restored.ProjectionProfileId
    $key=$restored.ProjectionProfiles | Where-Object LowerThird
    if($profile.IdleColor -ne '#123456' -or $profile.Font -ne 'Georgia' -or $profile.Size -ne 76 -or $profile.Foreground -ne '#ABCDEF' -or $profile.Songs -ne 'original' -or $key.Background -ne '#00B050'){throw 'Profile migration failed'}
    'PASS existing background and Bible preferences retained, chroma profile available independently'
}
if([version]$Version -ge [version]'0.22.0'){
    if($restored.MusicPlaylists[0].Tracks[0] -ne $video -or $restored.MusicPlaylists[0].Tracks[1] -cne $link -or $restored.SavedQueues[1].Tracks.$song -cne $link){throw 'Video playlist entry or YouTube binding lost'}
    'PASS music playlist and named queue with video and YouTube sources retained'
}
if([version]$Version -ge [version]'0.15.0' -and ($restored.VideoPlaylist.Count -ne 1 -or $restored.VideoPlaylist[0] -ne $video -or $restored.VideoIndex -ne 0)){throw 'Video playlist was not retained'}
if([version]$Version -ge [version]'0.16.0' -and ($restored.ComparisonPrimary -ne $false -or $restored.ComparisonPort -ne 47642)){throw 'Comparison settings were not retained'}
if([version]$Version -ge [version]'0.16.1' -and ($restored.MusicRepeat -ne 'all' -or $restored.MusicShuffle -ne $true -or $restored.BibleSecondary -ne 'comparison-test')){throw 'Music or second Bible settings were not retained'}
if($restored.ClearKey -ne 'Escape' -or $restored.SongQueue.Count -ne 1 -or $restored.SongQueue[0] -ne $song -or $restored.SongTracks.$song -ne $track -or $restored.SavedQueues[0].Id -ne $queueId -or $restored.SavedQueues[0].Tracks.$song -ne $track){throw 'Queue, music bindings or shortcuts were not retained'}
if((Get-FileHash $session).Hash -ne $sessionHash){throw 'Session marker changed'}
if([version]$Version -ge [version]'0.7.0'){
    if((Get-FileHash (Join-Path $target 'tdjson.dll')).Hash -ne (Get-FileHash (Join-Path $Payload 'tdjson.dll')).Hash){throw 'Installed Telegram library differs'}
    & (Join-Path $workspace 'tools\dotnet\dotnet.exe') (Join-Path $workspace 'tests\TelegramChecks\bin\Release\net10.0-windows10.0.19041.0\TelegramChecks.dll') --native-directory $target
    if($LASTEXITCODE -ne 0){throw 'Installed Telegram native dependencies do not load'}
}
if([version]$Version -ge [version]'0.8.0'){
    & (Join-Path $PSScriptRoot 'unigram-payload-check.ps1') -Payload (Join-Path $target 'Unigram')
    & (Join-Path $workspace 'tools/dotnet/dotnet.exe') (Join-Path $workspace 'tests/UnigramHostChecks/bin/Release/net10.0-windows/UnigramHostChecks.dll') --unigram-startup (Join-Path $target 'Unigram/Telegram.exe')
    if($LASTEXITCODE -ne 0){throw 'Installed Unigram failed its isolated startup check'}
}
if([version]$Version -ge [version]'0.30.1' -and $baselineVersion){
    $liveStateHash=(Get-FileHash (Join-Path $data 'state.json')).Hash
    $rollback=Start-Process -FilePath $BaselineSetup -ArgumentList '/VERYSILENT','/SUPPRESSMSGBOXES','/NORESTART',('/DIR='+$target),'/NOICONS' -WindowStyle Hidden -Wait -PassThru
    if($rollback.ExitCode -ne 0 -or [Diagnostics.FileVersionInfo]::GetVersionInfo((Join-Path $target 'ServiceCenter.exe')).ProductVersion.Split('+')[0] -ne $baselineVersion){throw 'Rollback failed'}
    if($liveStateHash -ne (Get-FileHash (Join-Path $data 'state.json')).Hash){throw 'Rollback changed settings'}
    "PASS rollback to $baselineVersion without overwriting current settings"
}
$p=Start-Process -FilePath (Join-Path $target 'unins000.exe') -ArgumentList '/VERYSILENT','/SUPPRESSMSGBOXES','/NORESTART' -WindowStyle Hidden -Wait -PassThru
if($p.ExitCode -ne 0 -or (Test-Path (Join-Path $target 'ServiceCenter.exe'))){throw 'Uninstall failed'}
if(!(Test-Path (Join-Path $data 'state.json'))){throw 'Settings lost after uninstall'}
if((Get-FileHash $session).Hash -ne $sessionHash){throw 'Session marker lost after uninstall'}
if([version]$Version -ge [version]'0.30.0'){
    if((Get-FileHash $journal).Hash -ne $journalHash){throw 'Jarvis history changed on install, launch or uninstall'}
    'PASS protected Jarvis history retained unchanged'
}
'PASS isolated installer, reinstall, installed binary hash, legacy settings, launch, uninstall, data retention'
'Test installer uses a distinct AppId, no shortcuts, no Run registry entry and no uninstall registration; user installation was not changed.'
