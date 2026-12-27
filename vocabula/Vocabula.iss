; Vocabula installer (Inno Setup 6).
;
; Build first, from the repository root:
;   dotnet publish vocabula/Vocabula.csproj -c Release -r win-x64 --self-contained true
; then:
;   & "C:\Program Files (x86)\Inno Setup 6\ISCC.exe" vocabula\Vocabula.iss
;
; The setup executable is written to Releases\ (untracked).  The version appears on four lines below and must
; match <Version> in Vocabula.csproj.  Never change AppId: Inno Setup uses it to upgrade an existing installation
; in place.  The name people see is lowercase, vocabula (#43); file and folder names keep the capital, so an
; existing installation, its settings and its updates are found where they were.

[Setup]
AppName=vocabula
AppVersion=0.1.10
AppVerName=vocabula 0.1.10
VersionInfoVersion=0.1.10.0
VersionInfoDescription=vocabula: terminology management.
AppComments=Terminology management.
AppPublisher=multifarious
AppPublisherURL=https://multifarious.filkin.com/
AppSupportURL=https://multifarious.filkin.com/
AppCopyright=Copyright (C) multifarious
AppId={{F670E7B3-3D7A-48CA-9E98-6572C08830F6}
DefaultDirName={autopf}\Vocabula
DefaultGroupName=vocabula
DisableProgramGroupPage=yes
UninstallDisplayIcon={app}\Vocabula.exe
Compression=lzma2
SolidCompression=yes
OutputDir=..\Releases
OutputBaseFilename=VocabulaSetup-0.1.10
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
MinVersion=10.0
WizardStyle=modern
SetupIconFile=Resources\Vocabula.ico
; Per-user install, no administrator rights needed (installs under %LocalAppData%\Programs), so an update started
; by the program shows no UAC prompt.
PrivilegesRequired=lowest
; The termbase file types below change what opens .ttb and .sdltb: Explorer is told when they do.
ChangesAssociations=yes
; Setup asks for its language, with Windows' own already chosen (#23).  A silent update doesn't ask.  The choice is for
; Setup only: vocabula has its own language setting.
ShowLanguageDialog=yes

; [Languages], and vocabula's own texts in each language ({cm:…} below).
#include "Installer\Languages.iss"

[Files]
; Everything from the self-contained publish folder
Source: "bin\Release\net10.0-windows\win-x64\publish\*"; DestDir: "{app}"; Flags: ignoreversion recursesubdirs createallsubdirs

[InstallDelete]
; Shortcuts made by versions that wrote the name with a capital: Windows ignores the case of file names, so
; without this an upgrade would keep the old name.  They are made again, lowercase, below.
Type: files; Name: "{group}\Vocabula.lnk"
Type: files; Name: "{autodesktop}\Vocabula.lnk"
Type: dirifempty; Name: "{group}"

[Icons]
Name: "{group}\vocabula"; Filename: "{app}\Vocabula.exe"; WorkingDir: "{app}"
Name: "{autodesktop}\vocabula"; Filename: "{app}\Vocabula.exe"; WorkingDir: "{app}"; Tasks: desktopicon

[Tasks]
Name: "desktopicon"; Description: "{cm:CreateDesktopIcon}"; GroupDescription: "{cm:AdditionalIcons}"
; Termbase files (#55): .ttb opens with vocabula unless unticked; .sdltb, MultiTerm's own format, only if ticked.
; An update keeps the choices made before (Inno Setup remembers tasks).
Name: "openttb"; Description: "{cm:OpenTtb}"; GroupDescription: "{cm:TermbaseFiles}"
Name: "opensdltb"; Description: "{cm:OpenSdltb}"; GroupDescription: "{cm:TermbaseFiles}"; Flags: unchecked

[Registry]
; vocabula's file types, per user (HKCU, as the whole install is), so they take precedence over a registration made
; for all users (Trados Studio's) and need no administrator rights.  Ui/FileTypes.cs writes the same keys from
; Settings.  Uninstalling removes them, and the other program's registration applies again.
Root: HKCU; Subkey: "Software\Classes\Vocabula.Termbase.ttb"; ValueType: string; ValueData: "{cm:TermbaseType}"; Flags: uninsdeletekey
Root: HKCU; Subkey: "Software\Classes\Vocabula.Termbase.ttb\DefaultIcon"; ValueType: string; ValueData: """{app}\Vocabula.exe"",0"
Root: HKCU; Subkey: "Software\Classes\Vocabula.Termbase.ttb\shell\open\command"; ValueType: string; ValueData: """{app}\Vocabula.exe"" ""%1"""
Root: HKCU; Subkey: "Software\Classes\Vocabula.Termbase.sdltb"; ValueType: string; ValueData: "{cm:TermbaseType}"; Flags: uninsdeletekey
Root: HKCU; Subkey: "Software\Classes\Vocabula.Termbase.sdltb\DefaultIcon"; ValueType: string; ValueData: """{app}\Vocabula.exe"",0"
Root: HKCU; Subkey: "Software\Classes\Vocabula.Termbase.sdltb\shell\open\command"; ValueType: string; ValueData: """{app}\Vocabula.exe"" ""%1"""
; Offered in Open with for both, whatever is chosen.
Root: HKCU; Subkey: "Software\Classes\.ttb\OpenWithProgids"; ValueType: none; ValueName: "Vocabula.Termbase.ttb"; Flags: uninsdeletevalue
Root: HKCU; Subkey: "Software\Classes\.sdltb\OpenWithProgids"; ValueType: none; ValueName: "Vocabula.Termbase.sdltb"; Flags: uninsdeletevalue
; Left behind empty, the keys go too.
Root: HKCU; Subkey: "Software\Classes\.ttb\OpenWithProgids"; Flags: uninsdeletekeyifempty
Root: HKCU; Subkey: "Software\Classes\.sdltb\OpenWithProgids"; Flags: uninsdeletekeyifempty
Root: HKCU; Subkey: "Software\Classes\.ttb"; Flags: uninsdeletekeyifempty
Root: HKCU; Subkey: "Software\Classes\.sdltb"; Flags: uninsdeletekeyifempty
; The default for each extension, when its task is ticked.
Root: HKCU; Subkey: "Software\Classes\.ttb"; ValueType: string; ValueName: ""; ValueData: "Vocabula.Termbase.ttb"; Flags: uninsdeletevalue; Tasks: openttb
Root: HKCU; Subkey: "Software\Classes\.sdltb"; ValueType: string; ValueName: ""; ValueData: "Vocabula.Termbase.sdltb"; Flags: uninsdeletevalue; Tasks: opensdltb
; vocabula as a registered application, so it is listed in Windows' Default apps.
Root: HKCU; Subkey: "Software\multifarious\vocabula\Capabilities"; ValueType: string; ValueName: "ApplicationName"; ValueData: "vocabula"; Flags: uninsdeletekey
Root: HKCU; Subkey: "Software\multifarious\vocabula\Capabilities"; ValueType: string; ValueName: "ApplicationDescription"; ValueData: "{cm:TermbaseType}"
Root: HKCU; Subkey: "Software\multifarious\vocabula\Capabilities\FileAssociations"; ValueType: string; ValueName: ".ttb"; ValueData: "Vocabula.Termbase.ttb"
Root: HKCU; Subkey: "Software\multifarious\vocabula\Capabilities\FileAssociations"; ValueType: string; ValueName: ".sdltb"; ValueData: "Vocabula.Termbase.sdltb"
Root: HKCU; Subkey: "Software\multifarious\vocabula"; Flags: uninsdeletekeyifempty
Root: HKCU; Subkey: "Software\multifarious"; Flags: uninsdeletekeyifempty
Root: HKCU; Subkey: "Software\RegisteredApplications"; ValueType: string; ValueName: "vocabula"; ValueData: "Software\multifarious\vocabula\Capabilities"; Flags: uninsdeletevalue

[Run]
; Option to launch after an interactive install
Filename: "{app}\Vocabula.exe"; Description: "{cm:LaunchProgram,vocabula}"; Flags: nowait postinstall skipifsilent
; After a silent update started by the program itself (/VERYSILENT), start it again
Filename: "{app}\Vocabula.exe"; Flags: nowait; Check: IsSilentInstall

; Settings in %AppData%\Vocabula (including encrypted keys) and logs in %LocalAppData%\Vocabula are left in place on
; uninstall, so a reinstall keeps them.  Termbases are wherever the person saved them and are never touched.

[Code]
// True when run with /SILENT or /VERYSILENT (an update the program started); the [Run] entry above then restarts it.
function IsSilentInstall: Boolean;
begin
  Result := WizardSilent;
end;
