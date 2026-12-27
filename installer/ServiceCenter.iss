#ifndef AppVersion
  #define AppVersion "0.32.9"
#endif
#ifndef AppPayload
  #define AppPayload "..\artifacts\release-" + AppVersion + "\app"
#endif
[Setup]
#ifdef TestBuild
AppId={{B2E196C7-B02C-4D30-92BD-0655D6EF4012}
AppName=ServiceCenter Installer Test
CreateUninstallRegKey=no
#else
AppId={{89DC1A88-BE65-48A2-A965-5AFC40DA5961}
AppName=SINAI
UsePreviousGroup=no
#endif
AppVersion={#AppVersion}
DefaultDirName={localappdata}\Programs\ServiceCenter
DefaultGroupName=SINAI
VersionInfoProductName=SINAI
VersionInfoDescription=SINAI
PrivilegesRequired=lowest
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
MinVersion=10.0.19041
OutputDir=..\artifacts
#ifdef TestBuild
OutputBaseFilename=ServiceCenter-Test-Setup-{#AppVersion}
#else
OutputBaseFilename=ServiceCenter-Setup-{#AppVersion}
#endif
#ifdef TestBuild
Compression=zip/1
SolidCompression=no
#else
Compression=lzma2/fast
SolidCompression=yes
#endif
UninstallDisplayIcon={app}\ServiceCenter.exe
SetupIconFile=..\src\ServiceCenter\Assets\Brand\ServiceCenter.ico
CloseApplications=yes
RestartApplications=no
WizardStyle=modern
LicenseFile=..\LICENSE
DisableProgramGroupPage=yes
[Languages]
Name: "russian"; MessagesFile: "compiler:Languages\Russian.isl"
Name: "ukrainian"; MessagesFile: "compiler:Languages\Ukrainian.isl"
[Files]
Source: "{#AppPayload}\*"; DestDir: "{app}"; Excludes: "*.pdb,*.dpapi,*.session,*.pfx,*.dmp,*.pyc,.~lock.*,*.tmp,*.bak"; Flags: ignoreversion recursesubdirs createallsubdirs
#ifndef TestBuild
[Icons]
Name: "{autodesktop}\SINAI"; Filename: "{app}\ServiceCenter.exe"
Name: "{group}\SINAI"; Filename: "{app}\ServiceCenter.exe"
[Run]
Filename: "{app}\ServiceCenter.exe"; Description: "Запустить / Запустити"; Flags: nowait postinstall skipifsilent
[Registry]
Root: HKCU; Subkey: "Software\Microsoft\Windows\CurrentVersion\Run"; ValueType: none; ValueName: "ServiceCenter"; Flags: uninsdeletevalue
Root: HKCU; Subkey: "Software\Classes\AppUserModelId\ServiceCenter.Telegram"; Flags: uninsdeletekey
Root: HKCU; Subkey: "Software\Classes\CLSID\{{AF8D8F1A-4B1C-4E76-9E6B-189BC341402A}"; Flags: uninsdeletekey

[Code]
procedure RetireOldLink(OldName, NewName: String);
var
  Shell, Link: Variant;
  Target: String;
begin
  if not FileExists(OldName) or not FileExists(NewName) then Exit;
  try
    Shell := CreateOleObject('WScript.Shell');
    Link := Shell.CreateShortcut(OldName);
    Target := Link.TargetPath;
    if (CompareText(Target, ExpandConstant('{app}\ServiceCenter.exe')) = 0)
      and (Link.Arguments = '') then
      DeleteFile(OldName);
  except
    Log('Legacy shortcut retained: ' + GetExceptionMessage);
  end;
end;

procedure CurStepChanged(CurStep: TSetupStep);
begin
  if CurStep = ssPostInstall then
  begin
    RetireOldLink(ExpandConstant('{autodesktop}\Центр служения.lnk'),
      ExpandConstant('{autodesktop}\SINAI.lnk'));
    RetireOldLink(ExpandConstant('{userprograms}\Центр служения\Центр служения.lnk'),
      ExpandConstant('{group}\SINAI.lnk'));
  end;
end;
#endif
