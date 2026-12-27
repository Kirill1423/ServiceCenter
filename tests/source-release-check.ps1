# SPDX-License-Identifier: GPL-3.0-only
param([string]$Archive,[switch]$NativeBaseline,[string]$Version='0.9.0')
$ErrorActionPreference='Stop'
$root=[IO.Path]::GetFullPath((Join-Path $PSScriptRoot '..'))
if(!$Archive){$Archive=Join-Path $root "artifacts/ServiceCenter-Source-$Version.zip"}
Add-Type -TypeDefinition @'
using System;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Collections.Generic;
using System.Security.Cryptography;
public static class ServiceCenterSourceAudit {
    public static int Verify(string root,string archive,bool nativeOnly) {
        using var zip=ZipFile.OpenRead(archive);
        var names=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        int checkedFiles=0;
        foreach(var entry in zip.Entries) {
            var name=entry.FullName;
            if(!names.Add(name))throw new Exception("Duplicate archive path: "+name);
            if(nativeOnly && !(name.StartsWith("src/Unigram/")||name.StartsWith("src/Win2D/")||name.StartsWith("src/wallet-engine/")||name.StartsWith("src/tlottie/")||name=="src/ServiceCenter/Telegram/Unigram/BridgeProtocol.cs"||name=="src/ServiceCenter/Telegram/Unigram/CommandProtocol.cs"))continue;
            if(name.StartsWith("source-pins/"))continue;
            if(name.Split('/').Any(p=>p==".."||p==".git"||p=="bin"||p=="obj"||p=="node_modules"||p=="target"))throw new Exception("Unexpected generated/source path: "+name);
            if(name.StartsWith("tests/smoke-")||name.EndsWith(".session")||name.EndsWith(".dmp")||name.EndsWith(".dpapi"))throw new Exception("Runtime data in source archive: "+name);
            string file=Path.GetFullPath(Path.Combine(root,name=="README.md" && zip.GetEntry("docs/Public-README.md")!=null ? "docs/Public-README.md" : name));
            if(!file.StartsWith(root+Path.DirectorySeparatorChar,StringComparison.OrdinalIgnoreCase))throw new Exception("Archive path escaped project");
            if(!File.Exists(file))throw new Exception("Source file missing: "+name);
            using var stored=entry.Open();using var current=File.OpenRead(file);
            if(!SHA256.HashData(stored).SequenceEqual(SHA256.HashData(current)))throw new Exception("Source differs from archive: "+name);
            checkedFiles++;
        }
        if(checkedFiles<1000)throw new Exception("Incomplete source archive");
        if(!nativeOnly)foreach(string required in new[]{"LICENSE","SOURCE-BUILD.md","build.ps1","Package-Source.ps1","src/ServiceCenter/BuildInfo.cs","src/ServiceCenter/NoticeUi.cs","src/ServiceCenter/Assets/bible-transparent.png","src/ServiceCenter/Assets/Brand/logo.svg","src/ServiceCenter/Assets/Icons/Lucide-LICENSE.txt","src/Unigram/Telegram/Telegram.WinUI.csproj","src/Unigram/Libraries/tdjson/tdjson.patch","source-pins/unigram-submodule-pins.txt"})if(!names.Contains(required))throw new Exception("Required source input missing: "+required);
        if(!nativeOnly && !names.Contains("docs/Public-README.md") && (!names.Contains("docs/18-update-090.md")||!names.Contains("tests/PolishChecks/Program.cs")))throw new Exception("Missing legacy docs or tests");
        return checkedFiles;
    }
}
'@
$count=[ServiceCenterSourceAudit]::Verify($root,[IO.Path]::GetFullPath($Archive),$NativeBaseline.IsPresent)
if(!$NativeBaseline -and [version]$Version -ge [version]'0.30.1'){
    $zip=[IO.Compression.ZipFile]::OpenRead([IO.Path]::GetFullPath($Archive))
    try{
        foreach($file in @('README.md','src/ServiceCenter.UpdateHost/Program.cs','src/ServiceCenter/Updates/ReleaseTicket.cs','src/ServiceCenter/Updates/UpdateUi.cs','src/ServiceCenter/Updates/ReleaseFeed.cs','src/ServiceCenter/Updates/UpdateBackup.cs','tests/Update301Checks/Program.cs','src/ServiceCenter.Speech/SpeechReceiver.cs','src/ServiceCenter.SpeechSender/RecognitionSession.cs','Sign-Release.ps1','Prepare-PublicBuild.ps1','docs/41-update-0301.md')){
            if(!$zip.GetEntry($file)){throw "Missing public source: $file"}
        }
        if([version]$Version -ge [version]'0.32.9'){
            foreach($file in @('docs/diagnostics.md','docs/phone-phrases.md','src/ServiceCenter/Assistant/PhonePhrases.cs','src/ServiceCenter/Assistant/QueueDialogue.cs','src/ServiceCenter/Assistant/PhoneDialogue.cs','src/ServiceCenter/Assistant/SongCommands.cs','src/ServiceCenter/Service/SystemDiagnostics.cs','src/ServiceCenter/Service/DiagnosticsSettings.cs')){
                if(!$zip.GetEntry($file)){throw "Missing SINAI source or guide $file"}
            }
        }
        if([version]$Version -ge [version]'0.32.8'){
            foreach($file in @('JarvisContext','PhoneMemory','SermonHints','SermonUi')){
                if(!$zip.GetEntry("src/ServiceCenter/Assistant/$file.cs")){throw "Missing assistant module $file"}
            }
            foreach($guide in @('jarvis-memory','sermon-hints')){
                if(!$zip.GetEntry("docs/$guide.md")){throw "Missing guide $guide"}
            }
        }
        if([version]$Version -ge [version]'0.32.7'){
            foreach($file in @('PhoneHistory','PhoneAlerts','PhoneIncoming','PhoneSending','PhoneSendingUi','VoiceTelegram','PhoneMaterials','PhoneSlideEdit','JarvisBotFiles')){
                if(!$zip.GetEntry("src/ServiceCenter/Assistant/$file.cs")){throw "Missing bot module $file"}
            }
            if(!$zip.GetEntry('docs/phone-materials.md')){throw 'Missing operator guide'}
        }
        if([version]$Version -ge [version]'0.32.6'){
            foreach($file in @('src/ServiceCenter/Assistant/PhonePlayback.cs','src/ServiceCenter/Assistant/PhoneControl.cs','src/ServiceCenter/Computers/PhoneRouting.cs','docs/54-update-0326.md')){
                if(!$zip.GetEntry($file)){throw "Missing phone control source $file"}
            }
        }
        if([version]$Version -ge [version]'0.32.5'){
            foreach($file in @('src/ServiceCenter/ChoirUi.cs','src/ServiceCenter/Songs/SongWorkbench.cs','src/ServiceCenter/Video/CompositionPlayer.cs','src/ServiceCenter/Video/VideoView.cs','docs/53-update-0325.md')){
                if(!$zip.GetEntry($file)){throw "Missing source: $file"}
            }
        }
        if([version]$Version -ge [version]'0.32.4'){
            foreach($file in @('src/ServiceCenter/SlideOverview.cs','src/ServiceCenter/Bible/BibleFrames.cs','src/ServiceCenter/Motion.cs','src/Unigram/Telegram/Controls/MasterDetailView.cs','docs/52-update-0324.md')){
                if(!$zip.GetEntry($file)){throw "Missing presenter source: $file"}
            }
        }
        if([version]$Version -ge [version]'0.32.3'){
            foreach($file in @('src/ServiceCenter/Assistant/BotAssignments.cs','src/ServiceCenter/Assistant/PhoneDelegation.cs','src/ServiceCenter/Telegram/Unigram/CommandProtocol.cs','src/Unigram/Telegram/Services/ServiceCenterIntegration.WinUI.cs','tests/Update30Checks/AssignmentChecks.cs','tests/UnigramCommandChecks/Program.cs','docs/51-update-0323.md')){
                if(!$zip.GetEntry($file)){throw "Missing assignment source: $file"}
            }
        }
        if([version]$Version -ge [version]'0.32.2'){
            foreach($file in @('src/ServiceCenter/Assistant/JarvisBotAccess.cs','src/ServiceCenter/Assistant/JarvisBotApi.cs','src/ServiceCenter/Assistant/JarvisBotSession.cs','src/ServiceCenter/Assistant/JarvisBotUi.cs','src/ServiceCenter/Assistant/JarvisBotPeople.cs','tests/Update30Checks/PhoneChecks.cs','docs/50-update-0322.md')){
                if(!$zip.GetEntry($file)){throw "Missing bot source: $file"}
            }
            if($zip.Entries.FullName -match '\.dpapi$'){throw "Private storage in archive"}
        }
        if([version]$Version -ge [version]'0.32.1'){
            foreach($file in @('src/ServiceCenter/Assistant/DelegationReply.cs','src/ServiceCenter/Assistant/DelegationUi.cs','src/ServiceCenter/Assistant/JarvisList.cs','src/ServiceCenter/Assistant/AssistantTasks.cs','docs/49-update-0321.md')){
                if(!$zip.GetEntry($file)){throw "Missing Jarvis source: $file"}
            }
        }
        if([version]$Version -ge [version]'0.32.0'){
            foreach($file in @('src/ServiceCenter/Assistant/JarvisRun.cs','src/ServiceCenter/Assistant/JarvisPlan.cs','src/ServiceCenter/Assistant/JarvisActions.cs','src/ServiceCenter/Assistant/JarvisSongs.cs','docs/48-update-0320.md')){
                if(!$zip.GetEntry($file)){throw "Missing Jarvis source: $file"}
            }
        }
        if([version]$Version -ge [version]'0.31.6'){
            foreach($file in @('src/ServiceCenter/Computers/LoadPanel.cs','src/ServiceCenter/Computers/MachineLoad.cs','docs/47-update-0316.md')){
                if(!$zip.GetEntry($file)){throw "Missing diagnostics source: $file"}
            }
        }
        if([version]$Version -ge [version]'0.31.5'){
            foreach($file in @('src/ServiceCenter/Computers/ServiceControl.cs','src/ServiceCenter/Computers/ServiceControlsUi.cs','src/ServiceCenter/Components/PeerCatalog.cs','src/ServiceCenter.SpeechSender/ManagedSession.cs','docs/46-update-0315.md')){
                if(!$zip.GetEntry($file)){throw "Missing service controls source: $file"}
            }
        }
        if([version]$Version -ge [version]'0.31.4'){
            foreach($file in @('src/ServiceCenter/Computers/ComputerDiscovery.cs','src/ServiceCenter/Computers/PairPrompt.cs','docs/45-update-0314.md')){
                if(!$zip.GetEntry($file)){throw "Missing computer discovery source: $file"}
            }
        }
        if([version]$Version -ge [version]'0.31.3'){
            foreach($file in @('src/ServiceCenter/Components/ComponentFiles.cs','src/ServiceCenter/Components/ComponentSettings.cs','src/ServiceCenter/Components/ComponentRuntime.cs','tests/Update313Checks/Program.cs','tests/Update313Checks/Update313Checks.csproj','docs/44-update-0313.md')){
                if(!$zip.GetEntry($file)){throw "Missing component source: $file"}
            }
        }
        if([version]$Version -ge [version]'0.31.1'){
            foreach($file in @('src/ServiceCenter/Computers/ComputerLink.cs','src/ServiceCenter/Computers/ComputerSettings.cs','src/ServiceCenter/Computers/ComputerServices.cs','src/ServiceCenter.Speech/LocalSpeechLink.cs','tests/Update311Checks/Program.cs','tests/Update311Checks/Update311Checks.csproj','docs/43-update-0311.md','Publish-SpeechSender.ps1')){
                if(!$zip.GetEntry($file)){throw "Missing pairing source: $file"}
            }
        }
        if([version]$Version -ge [version]'0.31.0'){
            foreach($file in @('src/ServiceCenter/Setup/ComputerSetup.cs','src/ServiceCenter/Setup/SetupWizard.cs','src/ServiceCenter/Setup/SetupSettings.cs','tests/Update31Checks/Program.cs','tests/Update31Checks/Update31Checks.csproj','docs/42-update-0310.md')){
                if(!$zip.GetEntry($file)){throw "Missing initial setup source: $file"}
            }
        }
        foreach($entry in $zip.Entries){
            if($entry.FullName -match '(?i)(^|/)(\.git|\.github|state\.json|original-request\.txt)(/|$)|\.(db|sqlite|pfx|p12|key|pem|env|dmp|user|session|dpapi|log|tmp)$'){throw "Unexpected private file: $($entry.FullName)"}
        }
    }finally{$zip.Dispose()}
    "PASS public source $Version ($count matching files)"
    return
}
if(!$NativeBaseline -and [version]$Version -ge [version]'0.10.0'){
    $zip=[IO.Compression.ZipFile]::OpenRead([IO.Path]::GetFullPath($Archive))
    try{foreach($file in @('src/ServiceCenter.Speech/SpeechReceiver.cs','src/ServiceCenter.SpeechSender/RecognitionSession.cs','src/ServiceCenter/SpeechUi.cs','docs/19-subtitles.md','Publish-SpeechSender.ps1','Prepare-SpeechAssets.ps1','installer/speech/Whisper.net-LICENSE.txt')){if(!$zip.GetEntry($file)){throw "Missing speech source: $file"}}}finally{$zip.Dispose()}
}
if(!$NativeBaseline -and [version]$Version -ge [version]'0.11.0' -and [version]$Version -lt [version]'0.12.0'){
    $zip=[IO.Compression.ZipFile]::OpenRead([IO.Path]::GetFullPath($Archive))
    try{foreach($file in @('src/ServiceCenter/OperatorBrowser.cs','src/ServiceCenter/OperatorGifWindow.cs','src/ServiceCenter/BrowserUi.cs','tests/BrowserChecks/Program.cs','docs/20-browser-gif.md')){if(!$zip.GetEntry($file)){throw "Missing browser source: $file"}}}finally{$zip.Dispose()}
}
if(!$NativeBaseline -and [version]$Version -ge [version]'0.12.0'){
    $zip=[IO.Compression.ZipFile]::OpenRead([IO.Path]::GetFullPath($Archive))
    try{foreach($file in @('src/ServiceCenter/TitleBarUi.cs','src/ServiceCenter/PreparationUi.cs','src/ServiceCenter/OfficeJob.cs','src/ServiceCenter/Telegram/QuickSongSearch.cs','tests/Update12Checks/Program.cs','docs/21-update-0120.md')){if(!$zip.GetEntry($file)){throw "Missing update source: $file"}};foreach($removed in @('src/ServiceCenter/OperatorBrowser.cs','src/ServiceCenter/OperatorGifWindow.cs','src/ServiceCenter/BrowserUi.cs')){if($zip.GetEntry($removed)){throw "Removed source present: $removed"}}}finally{$zip.Dispose()}
}
if(!$NativeBaseline -and [version]$Version -ge [version]'0.13.0'){
    $zip=[IO.Compression.ZipFile]::OpenRead([IO.Path]::GetFullPath($Archive))
    try{
        foreach($file in @('src/ServiceCenter/Telegram/ChatNoticeUi.cs','src/Unigram/Telegram/Services/NotificationsService.cs','src/Unigram/Telegram/Navigation/WindowContext.WinUI.cs','src/ServiceCenter/Bible/BibleSlides.cs','tests/Update13Checks/Program.cs','docs/22-update-0130.md')){
            if(!$zip.GetEntry($file)){throw "Missing 0.13.0 source: $file"}
        }
    }finally{$zip.Dispose()}
}
if(!$NativeBaseline -and [version]$Version -ge [version]'0.14.0'){
    $zip=[IO.Compression.ZipFile]::OpenRead([IO.Path]::GetFullPath($Archive))
    try{
        foreach($file in @('src/ServiceCenter/Telegram/PresentationActionsUi.cs','src/ServiceCenter/Telegram/PresentationChoiceUi.cs','src/ServiceCenter/Telegram/PresentationFiles.cs','src/ServiceCenter/Telegram/PresentationComparison.cs','src/Unigram/Telegram/Services/ServiceCenterIntegration.WinUI.cs','src/Unigram/Telegram/Controls/Messages/Content/DocumentContent.xaml.cs','src/Unigram/Telegram/Controls/Cells/SharedFileCell.xaml.cs','tests/Update14Checks/Program.cs','docs/23-update-0140.md')){
            if(!$zip.GetEntry($file)){throw "Missing 0.14.0 source: $file"}
        }
    }finally{$zip.Dispose()}
}
if(!$NativeBaseline -and [version]$Version -ge [version]'0.15.0'){
    $zip=[IO.Compression.ZipFile]::OpenRead([IO.Path]::GetFullPath($Archive))
    try{
        foreach($file in @('src/ServiceCenter/Video/VideoFiles.cs','src/ServiceCenter/Video/VideoSession.cs','src/ServiceCenter/Video/VideoBrowser.cs','src/ServiceCenter/Video/VideoUi.cs','src/ServiceCenter/Video/VideoPlaybackUi.cs','src/Unigram/Telegram/Views/ChatView.xaml.cs','src/Unigram/Telegram/Views/Profile/ProfileTabPage.cs','tests/Update15Checks/Program.cs','tests/Update15Checks/bars.mp4','tests/Update15Checks/bars.webm','docs/24-update-0150.md')){
            if(!$zip.GetEntry($file)){throw "Missing 0.15.0 source: $file"}
        }
    }finally{$zip.Dispose()}
}
if(!$NativeBaseline -and [version]$Version -ge [version]'0.16.0'){
    $zip=[IO.Compression.ZipFile]::OpenRead([IO.Path]::GetFullPath($Archive))
    try{
        foreach($file in @('src/ServiceCenter/Comparison/SongComparison.cs','src/ServiceCenter/Comparison/ComparisonLink.cs','src/ServiceCenter/Comparison/SlideRepair.cs','src/ServiceCenter/Comparison/SlideText.cs','src/ServiceCenter/Comparison/ComparisonUi.cs','src/ServiceCenter/Comparison/ComparisonResultsUi.cs','src/ServiceCenter/Comparison/ComparisonActionsUi.cs','tests/Update16Checks/Program.cs','tests/Update16Checks/Interface.cs','docs/25-update-0160.md')){
            if(!$zip.GetEntry($file)){throw "Missing 0.16.0 source: $file"}
        }
    }finally{$zip.Dispose()}
}
if(!$NativeBaseline -and [version]$Version -ge [version]'0.16.1'){
    $zip=[IO.Compression.ZipFile]::OpenRead([IO.Path]::GetFullPath($Archive))
    try{
        foreach($file in @('src/ServiceCenter/Comparison/ComparisonSettingsUi.cs','src/ServiceCenter/SettingsUi.cs','src/ServiceCenter/Music/MusicUi.cs','src/ServiceCenter/Bible/BibleUi.cs','docs/26-update-0161.md')){
            if(!$zip.GetEntry($file)){throw "Missing 0.16.1 source: $file"}
        }
    }finally{$zip.Dispose()}
}
if(!$NativeBaseline -and [version]$Version -ge [version]'0.17.0'){
    $zip=[IO.Compression.ZipFile]::OpenRead([IO.Path]::GetFullPath($Archive))
    try{
        foreach($file in @('src/ServiceCenter/Assistant/AssistantUi.cs','src/ServiceCenter/Assistant/LocalModel.cs','src/ServiceCenter/Assistant/ModelRelay.cs','src/ServiceCenter/Assistant/AssistantTasks.cs','src/ServiceCenter/Assistant/AssistantSettings.cs','src/ServiceCenter/Assistant/DelegationUi.cs','src/ServiceCenter/Assistant/SlideAssistant.cs','src/ServiceCenter/Assistant/VerseHints.cs','src/Unigram/Telegram/Services/ServiceCenterIntegration.WinUI.cs','tests/Update17Checks/Program.cs','docs/27-update-0170.md')){
            if(!$zip.GetEntry($file)){throw "Missing 0.17.0 source: $file"}
        }
    }finally{$zip.Dispose()}
}
if(!$NativeBaseline -and [version]$Version -ge [version]'0.18.0'){
    $zip=[IO.Compression.ZipFile]::OpenRead([IO.Path]::GetFullPath($Archive))
    try{
        foreach($file in @('src/ServiceCenter/WindowBounds.cs','src/ServiceCenter/TitleBarUi.cs','src/ServiceCenter/DesignSystem.xaml','src/ServiceCenter/Telegram/ChatNoticeUi.cs','src/Unigram/Telegram/Views/MainPage.xaml','src/Unigram/Telegram/Views/MainPage.xaml.cs','tests/UnigramEndToEndChecks/Program.cs','tests/Update18Checks/Program.cs','docs/28-update-0180.md')){
            if(!$zip.GetEntry($file)){throw "Missing 0.18.0 source: $file"}
        }
    }finally{$zip.Dispose()}
}
if(!$NativeBaseline -and [version]$Version -ge [version]'0.19.0'){
    $zip=[IO.Compression.ZipFile]::OpenRead([IO.Path]::GetFullPath($Archive))
    try{
        foreach($file in @('src/ServiceCenter/Notes/PowerPointNotes.cs','src/ServiceCenter/Notes/SpeakerNotes.cs','src/ServiceCenter/Notes/LegacyNotes.cs','src/ServiceCenter/Notes/LegacyNotes.py','src/ServiceCenter/Notes/SpeakerNotesUi.cs','tests/Update19Checks/Program.cs','tests/Update19Checks/Interface.cs','docs/29-update-0190.md')){
            if(!$zip.GetEntry($file)){throw "Missing 0.19.0 source: $file"}
        }
    }finally{$zip.Dispose()}
}
if(!$NativeBaseline -and [version]$Version -ge [version]'0.20.0'){
    $zip=[IO.Compression.ZipFile]::OpenRead([IO.Path]::GetFullPath($Archive))
    try{
        foreach($file in @('src/ServiceCenter/Cache/CacheStorage.cs','src/ServiceCenter/Cache/PreparationWorker.cs','src/ServiceCenter/Cache/SlideArchive.cs','src/ServiceCenter/PreparationUi.cs','tests/Update20Checks/Program.cs','docs/30-update-0200.md')){
            if(!$zip.GetEntry($file)){throw "Missing 0.20.0 source: $file"}
        }
    }finally{$zip.Dispose()}
}
if(!$NativeBaseline -and [version]$Version -ge [version]'0.21.0'){
    $zip=[IO.Compression.ZipFile]::OpenRead([IO.Path]::GetFullPath($Archive))
    try{
        foreach($file in @('src/ServiceCenter/Materials/MaterialCatalog.cs','src/ServiceCenter/Materials/MaterialFiles.cs','src/ServiceCenter/Materials/MaterialInput.cs','src/ServiceCenter/Materials/MaterialPreview.cs','src/ServiceCenter/Materials/MaterialActions.cs','src/ServiceCenter/Materials/MaterialFolders.cs','src/ServiceCenter/Materials/MaterialsPane.cs','src/Unigram/Telegram/Services/ServiceCenterIntegration.WinUI.cs','tests/Update21Checks/Program.cs','docs/31-update-0210.md')){
            if(!$zip.GetEntry($file)){throw "Missing 0.21.0 source: $file"}
        }
    }finally{$zip.Dispose()}
}
if(!$NativeBaseline -and [version]$Version -ge [version]'0.22.0'){
    $zip=[IO.Compression.ZipFile]::OpenRead([IO.Path]::GetFullPath($Archive))
    try{
        foreach($file in @('src/ServiceCenter/Music/MusicOnline.cs','src/ServiceCenter/Music/MusicSources.cs','src/ServiceCenter/Music/MusicAudio.cs','src/ServiceCenter/Music/MusicUi.cs','src/ServiceCenter/Telegram/Unigram/BridgeProtocol.cs','src/Unigram/Telegram/Services/ServiceCenterIntegration.WinUI.cs','tests/Update22Checks/Update22Checks.csproj','tests/Update22Checks/Program.cs','tests/Update22Checks/soundtrack.mp4','docs/32-update-0220.md')){
            if(!$zip.GetEntry($file)){throw "Missing 0.22.0 source: $file"}
        }
    }finally{$zip.Dispose()}
}
if(!$NativeBaseline -and [version]$Version -ge [version]'0.23.0'){
    $zip=[IO.Compression.ZipFile]::OpenRead([IO.Path]::GetFullPath($Archive))
    try{
        foreach($file in @('src/ServiceCenter/Projection/ProjectionProfile.cs','src/ServiceCenter/Projection/ProjectionUi.cs','src/ServiceCenter/Projection/ProjectionSettings.cs','src/ServiceCenter/Bible/BibleSlides.cs','src/ServiceCenter/Notes/LegacyNotes.py','tests/Update23Checks/Update23Checks.csproj','tests/Update23Checks/Program.cs','docs/33-update-0230.md')){
            if(!$zip.GetEntry($file)){throw "Missing 0.23.0 source: $file"}
        }
    }finally{$zip.Dispose()}
}
if(!$NativeBaseline -and [version]$Version -ge [version]'0.24.0'){
    $zip=[IO.Compression.ZipFile]::OpenRead([IO.Path]::GetFullPath($Archive))
    try{
        foreach($file in @('src/ServiceCenter/Songs/SongTemplate.cs','src/ServiceCenter/Songs/SongText.cs','src/ServiceCenter/Songs/SongDeck.cs','src/ServiceCenter/Songs/SongBatch.cs','src/ServiceCenter/Songs/SongWorkbench.cs','src/ServiceCenter/Songs/TemplateSettings.cs','src/ServiceCenter/Telegram/Unigram/BridgeProtocol.cs','src/Unigram/Telegram/Services/ServiceCenterIntegration.WinUI.cs','tests/Update24Checks/Update24Checks.csproj','tests/Update24Checks/Program.cs','docs/34-update-0240.md')){
            if(!$zip.GetEntry($file)){throw "Missing 0.24.0 source: $file"}
        }
    }finally{$zip.Dispose()}
}
if(!$NativeBaseline -and [version]$Version -ge [version]'0.25.0'){
    $zip=[IO.Compression.ZipFile]::OpenRead([IO.Path]::GetFullPath($Archive))
    try{
        foreach($file in @('src/ServiceCenter/Comparison/LyricAlignment.cs','src/ServiceCenter/Comparison/SlideRepair.cs','src/ServiceCenter/Comparison/ComparisonLink.cs','src/ServiceCenter/Comparison/MaterialChannel.cs','src/ServiceCenter/Comparison/MaterialPacket.cs','src/ServiceCenter/Comparison/MaterialTransferUi.cs','tests/Update25Checks/Update25Checks.csproj','tests/Update25Checks/Program.cs','tests/Update15Checks/bars.mp4','docs/35-update-0250.md')){
            if(!$zip.GetEntry($file)){throw "Missing 0.25.0 source: $file"}
        }
    }finally{$zip.Dispose()}
}
if(!$NativeBaseline -and [version]$Version -ge [version]'0.26.0'){
    $zip=[IO.Compression.ZipFile]::OpenRead([IO.Path]::GetFullPath($Archive))
    try{
        foreach($file in @('src/ServiceCenter/Maintenance/LibraryAudit.cs','src/ServiceCenter/Maintenance/ReviewService.cs','src/ServiceCenter/Maintenance/AuditGrouping.cs','src/ServiceCenter/Maintenance/DeckInspector.cs','src/ServiceCenter/Maintenance/MaintenanceUi.cs','src/ServiceCenter/Maintenance/ReviewComparison.cs','tests/Update26Checks/Update26Checks.csproj','tests/Update26Checks/Program.cs','docs/36-update-0260.md')){
            if(!$zip.GetEntry($file)){throw "Missing 0.26.0 source: $file"}
        }
    }finally{$zip.Dispose()}
}
if(!$NativeBaseline -and [version]$Version -ge [version]'0.27.0'){
    $zip=[IO.Compression.ZipFile]::OpenRead([IO.Path]::GetFullPath($Archive))
    try{
        foreach($file in @('src/ServiceCenter/Plans/ServicePlans.cs','src/ServiceCenter/Plans/PlanPane.cs','src/ServiceCenter/Plans/StepCard.cs','src/ServiceCenter/Plans/PlanDialogs.cs','src/ServiceCenter/Plans/PlanPacket.cs','src/ServiceCenter/Plans/PlanTransfer.cs','tests/Update27Checks/Update27Checks.csproj','tests/Update27Checks/Program.cs','docs/37-update-0270.md')){
            if(!$zip.GetEntry($file)){throw "Missing 0.27.0 source: $file"}
        }
    }finally{$zip.Dispose()}
}
if(!$NativeBaseline -and [version]$Version -ge [version]'0.28.0'){
    $zip=[IO.Compression.ZipFile]::OpenRead([IO.Path]::GetFullPath($Archive))
    try{
        foreach($file in @('src/ServiceCenter/Service/ServiceSession.cs','src/ServiceCenter/Service/ProjectorMonitor.cs','src/ServiceCenter/Service/ServiceReadiness.cs','src/ServiceCenter/Service/ServiceDashboard.cs','src/ServiceCenter/Service/TelegramRecovery.cs','tests/Update28Checks/Update28Checks.csproj','tests/Update28Checks/Program.cs','docs/38-update-0280.md')){
            if(!$zip.GetEntry($file)){throw "Missing 0.28.0 source: $file"}
        }
    }finally{$zip.Dispose()}
}
if(!$NativeBaseline -and [version]$Version -ge [version]'0.29.0'){
    $zip=[IO.Compression.ZipFile]::OpenRead([IO.Path]::GetFullPath($Archive))
    try{
        foreach($file in @('src/ServiceCenter/Assistant/ModelTrials.cs','src/ServiceCenter/Assistant/ModelComparisonUi.cs','tests/Update29Checks/Update29Checks.csproj','tests/Update29Checks/Program.cs','tests/Update29Checks/Offline.cs','tests/Update29Checks/LiveTrial.cs','docs/39-update-0290.md')){
            if(!$zip.GetEntry($file)){throw "Missing 0.29.0 source: $file"}
        }
    }finally{$zip.Dispose()}
}
if(!$NativeBaseline -and [version]$Version -ge [version]'0.30.0'){
    $zip=[IO.Compression.ZipFile]::OpenRead([IO.Path]::GetFullPath($Archive))
    try{
        foreach($file in @('src/ServiceCenter/Assistant/JarvisActions.cs','src/ServiceCenter/Assistant/JarvisPlan.cs','src/ServiceCenter/Assistant/JarvisSongs.cs','src/ServiceCenter/Assistant/JarvisMemoryUi.cs','src/ServiceCenter/Assistant/JarvisJournal.cs','src/ServiceCenter/Assistant/JarvisAttachments.cs','src/ServiceCenter/Assistant/JarvisWeb.cs','src/ServiceCenter/Assistant/DelegationUi.cs','src/ServiceCenter/Telegram/Unigram/CommandProtocol.cs','src/Unigram/Telegram/Services/ServiceCenterIntegration.WinUI.cs','tests/Update30Checks/Update30Checks.csproj','tests/Update30Checks/Program.cs','docs/40-update-0300.md')){
            if(!$zip.GetEntry($file)){throw "Missing 0.30.0 source: $file"}
        }
    }finally{$zip.Dispose()}
}
if($NativeBaseline){"PASS native sources and shared protocols are byte-identical to the previous released source archive ($count files); unchanged release client can be reused"}
else{"PASS corresponding source archive: $count files match the workspace; required build inputs, licenses and redesign assets present; no generated test profile paths"}
exit 0
