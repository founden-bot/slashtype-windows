; Slashtype for Windows, the app from slashtype.co: installs for the current user only, so it never asks for an administrator.
#ifndef AppVersion
  #define AppVersion "1.0.0"
#endif
[Setup]
AppId={{6B2B473E-51A5-4C0F-9D5E-51A574797065}
AppName=Slashtype
AppVersion={#AppVersion}
AppVerName=Slashtype
AppPublisher=O-mega Enterprise, Inc.
AppPublisherURL=https://slashtype.co
AppSupportURL=https://slashtype.co/windows
VersionInfoVersion={#AppVersion}
VersionInfoCompany=O-mega Enterprise, Inc.
VersionInfoProductName=Slashtype
PrivilegesRequired=lowest
DefaultDirName={localappdata}\Programs\Slashtype
DisableProgramGroupPage=yes
DisableDirPage=yes
DisableReadyPage=yes
DisableWelcomePage=yes
MinVersion=10.0.18362
OutputDir=..\out
OutputBaseFilename=Slashtype-Setup-{#AppVersion}
SetupIconFile=..\assets\slashtype.ico
UninstallDisplayIcon={app}\Slashtype.exe
UninstallDisplayName=Slashtype
Compression=lzma2/max
SolidCompression=yes
WizardStyle=modern
CloseApplications=no

[Files]
Source: "..\out\app\*"; DestDir: "{app}"; Flags: ignoreversion

[Icons]
Name: "{autoprograms}\Slashtype"; Filename: "{app}\Slashtype.exe"

[Registry]
Root: HKCU; Subkey: "Software\Microsoft\Windows\CurrentVersion\Run"; ValueName: "Slashtype"; ValueType: none; Flags: dontcreatekey uninsdeletevalue

[Run]
Filename: "{app}\Slashtype.exe"; Flags: nowait; Check: (not InBackground) and (not WizardSilent)
Filename: "{app}\Slashtype.exe"; Parameters: "--background"; Flags: nowait; Check: InBackground

[UninstallRun]
Filename: "{app}\Slashtype.exe"; Parameters: "--quit"; RunOnceId: "Quit"; Flags: runhidden

[Code]
function InBackground: Boolean;
begin
  Result := ExpandConstant('{param:BACKGROUND|0}') = '1';
end;

function PrepareToInstall(var NeedsRestart: Boolean): String;
var
  Code: Integer;
begin
  if FileExists(ExpandConstant('{app}\Slashtype.exe')) then
    Exec(ExpandConstant('{app}\Slashtype.exe'), '--quit', '', SW_HIDE, ewWaitUntilTerminated, Code);
  Result := '';
end;
