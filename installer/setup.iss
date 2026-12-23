#ifndef AppVersion
  #define AppVersion "0.5.0"
#endif
[Setup]
AppId={{6B0E6B0C-6B1B-4E55-9C52-5F0B7E0E7A11}
AppName=Family Guard
AppVersion={#AppVersion}
DefaultDirName={autopf}\FamilyGuard
DisableDirPage=yes
DisableProgramGroupPage=yes
PrivilegesRequired=admin
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
MinVersion=10.0.17763
OutputDir=..\dist
OutputBaseFilename=FamilyGuard-Setup
Compression=lzma2
SolidCompression=yes
WizardStyle=modern
CloseApplications=force
UninstallDisplayName=Family Guard

[Languages]
Name: "he"; MessagesFile: "compiler:Languages\Hebrew.isl"

[Files]
Source: "..\dist\app\*"; DestDir: "{app}"; Flags: ignoreversion recursesubdirs

[Icons]
Name: "{commonprograms}\Family Guard"; Filename: "{app}\FamilyGuard.App.exe"
Name: "{commondesktop}\Family Guard"; Filename: "{app}\FamilyGuard.App.exe"

[Registry]
Root: HKLM; Subkey: "Software\Microsoft\Windows\CurrentVersion\Run"; ValueType: string; ValueName: "FamilyGuard"; ValueData: """{app}\FamilyGuard.App.exe"" --tray"; Flags: uninsdeletevalue

[Run]
Filename: "{app}\FamilyGuard.App.exe"; Description: "פתיחת Family Guard"; Flags: postinstall nowait skipifsilent runasoriginaluser

[UninstallRun]
Filename: "{sys}\taskkill.exe"; Parameters: "/F /IM FamilyGuard.App.exe"; Flags: runhidden; RunOnceId: "KillApp"
Filename: "{sys}\sc.exe"; Parameters: "stop FamilyGuard"; Flags: runhidden; RunOnceId: "Stop"
Filename: "{sys}\timeout.exe"; Parameters: "/t 4 /nobreak"; Flags: runhidden; RunOnceId: "Wait"
Filename: "{app}\FamilyGuard.Service.exe"; Parameters: "--cleanup"; Flags: runhidden; RunOnceId: "Rules"
Filename: "{sys}\sc.exe"; Parameters: "delete FamilyGuard"; Flags: runhidden; RunOnceId: "Delete"

[Code]
procedure Sc(Args: String);
var Rc: Integer;
begin
  Exec(ExpandConstant('{sys}\sc.exe'), Args, '', SW_HIDE, ewWaitUntilTerminated, Rc);
end;

function PrepareToInstall(var NeedsRestart: Boolean): String;
var Rc: Integer;
begin
  { עדכון גרסה: עוצרים לפני החלפת הקבצים }
  Sc('stop FamilyGuard');
  Exec(ExpandConstant('{sys}\taskkill.exe'), '/F /IM FamilyGuard.App.exe', '', SW_HIDE, ewWaitUntilTerminated, Rc);
  Sleep(3000);
  Result := '';
end;

procedure CurStepChanged(CurStep: TSetupStep);
begin
  if CurStep = ssPostInstall then
  begin
    Sc('create FamilyGuard binPath= "\"' + ExpandConstant('{app}\FamilyGuard.Service.exe') + '\"" start= auto DisplayName= "Family Guard"');
    Sc('failure FamilyGuard reset= 3600 actions= restart/5000/restart/5000/restart/30000');
    Sc('failureflag FamilyGuard 1');
    Sc('start FamilyGuard');
  end;
end;
