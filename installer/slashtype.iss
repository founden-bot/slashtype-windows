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
ShowLanguageDialog=no

[Languages]
Name: "English"; MessagesFile: "compiler:Default.isl"
#if FileExists(CompilerPath + "\Languages\Arabic.isl")
Name: "Arabic"; MessagesFile: "compiler:Languages\Arabic.isl"
#endif
#if FileExists(CompilerPath + "\Languages\BrazilianPortuguese.isl")
Name: "BrazilianPortuguese"; MessagesFile: "compiler:Languages\BrazilianPortuguese.isl"
#endif
#if FileExists(CompilerPath + "\Languages\Czech.isl")
Name: "Czech"; MessagesFile: "compiler:Languages\Czech.isl"
#endif
#if FileExists(CompilerPath + "\Languages\Danish.isl")
Name: "Danish"; MessagesFile: "compiler:Languages\Danish.isl"
#endif
#if FileExists(CompilerPath + "\Languages\Dutch.isl")
Name: "Dutch"; MessagesFile: "compiler:Languages\Dutch.isl"
#endif
#if FileExists(CompilerPath + "\Languages\Finnish.isl")
Name: "Finnish"; MessagesFile: "compiler:Languages\Finnish.isl"
#endif
#if FileExists(CompilerPath + "\Languages\French.isl")
Name: "French"; MessagesFile: "compiler:Languages\French.isl"
#endif
#if FileExists(CompilerPath + "\Languages\German.isl")
Name: "German"; MessagesFile: "compiler:Languages\German.isl"
#endif
#if FileExists(CompilerPath + "\Languages\Hebrew.isl")
Name: "Hebrew"; MessagesFile: "compiler:Languages\Hebrew.isl"
#endif
#if FileExists(CompilerPath + "\Languages\Hungarian.isl")
Name: "Hungarian"; MessagesFile: "compiler:Languages\Hungarian.isl"
#endif
#if FileExists(CompilerPath + "\Languages\Italian.isl")
Name: "Italian"; MessagesFile: "compiler:Languages\Italian.isl"
#endif
#if FileExists(CompilerPath + "\Languages\Japanese.isl")
Name: "Japanese"; MessagesFile: "compiler:Languages\Japanese.isl"
#endif
#if FileExists(CompilerPath + "\Languages\Korean.isl")
Name: "Korean"; MessagesFile: "compiler:Languages\Korean.isl"
#endif
#if FileExists(CompilerPath + "\Languages\Norwegian.isl")
Name: "Norwegian"; MessagesFile: "compiler:Languages\Norwegian.isl"
#endif
#if FileExists(CompilerPath + "\Languages\Polish.isl")
Name: "Polish"; MessagesFile: "compiler:Languages\Polish.isl"
#endif
#if FileExists(CompilerPath + "\Languages\Portuguese.isl")
Name: "Portuguese"; MessagesFile: "compiler:Languages\Portuguese.isl"
#endif
#if FileExists(CompilerPath + "\Languages\Russian.isl")
Name: "Russian"; MessagesFile: "compiler:Languages\Russian.isl"
#endif
#if FileExists(CompilerPath + "\Languages\Spanish.isl")
Name: "Spanish"; MessagesFile: "compiler:Languages\Spanish.isl"
#endif
#if FileExists(CompilerPath + "\Languages\Swedish.isl")
Name: "Swedish"; MessagesFile: "compiler:Languages\Swedish.isl"
#endif
#if FileExists(CompilerPath + "\Languages\Turkish.isl")
Name: "Turkish"; MessagesFile: "compiler:Languages\Turkish.isl"
#endif
#if FileExists(CompilerPath + "\Languages\Ukrainian.isl")
Name: "Ukrainian"; MessagesFile: "compiler:Languages\Ukrainian.isl"
#endif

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
