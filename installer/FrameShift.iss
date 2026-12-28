; Per-user installer for Frame Shift. Build it with tools\build-installer.ps1.

#ifndef AppVersion
  #error Pass /DAppVersion, or run tools\build-installer.ps1.
#endif
#ifndef PublishDir
  #error Pass /DPublishDir, or run tools\build-installer.ps1.
#endif

#define AppName "Frame Shift"
#define AppExe "FrameShift.exe"

[Setup]
; Keep this AppId unchanged so that new versions upgrade the existing installation.
AppId={{7B0E3B52-6C1D-4E0B-9A5E-3F6C1B7D2A94}
AppName={#AppName}
AppVersion={#AppVersion}
AppPublisherURL=https://github.com/lunf/frameshift
DefaultDirName={autopf}\{#AppName}
DisableProgramGroupPage=yes
; The registry decides whether Start with Windows is on, because the tray menu can change it later.
UsePreviousTasks=no
; Installs for the current user only, so no administrator rights are needed.
PrivilegesRequired=lowest
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
MinVersion=10.0.14393
; The same mutex as in FrameShift\Program.cs. Setup and uninstall ask the user to exit the app first.
AppMutex=Local\FrameShift.Wallpaper
CloseApplications=no
SetupIconFile=..\FrameShift\Assets\app.ico
UninstallDisplayIcon={app}\{#AppExe}
UninstallDisplayName={#AppName}
WizardStyle=modern
Compression=lzma2/max
SolidCompression=yes
OutputBaseFilename=FrameShift-v{#AppVersion}-Setup

[Tasks]
Name: "autostart"; Description: "Start {#AppName} with Windows"; Flags: unchecked

[Files]
Source: "{#PublishDir}\{#AppExe}"; DestDir: "{app}"; Flags: ignoreversion

[Icons]
Name: "{autoprograms}\{#AppName}"; Filename: "{app}\{#AppExe}"; WorkingDir: "{app}"

[Registry]
; Must match Autostart.BuildCommand, or the app's own Start with Windows item shows as off.
Root: HKCU; Subkey: "Software\Microsoft\Windows\CurrentVersion\Run"; ValueType: string; ValueName: "FrameShift"; ValueData: """{app}\{#AppExe}"" --working-directory ""{app}"""; Tasks: autostart

[Run]
Filename: "{app}\{#AppExe}"; WorkingDir: "{app}"; Description: "{cm:LaunchProgram,{#AppName}}"; Flags: nowait postinstall skipifsilent

[Code]
const
  RunKey = 'Software\Microsoft\Windows\CurrentVersion\Run';
  RunValue = 'FrameShift';

var
  TasksPageSeen: Boolean;

{ Start with Windows may already be on, possibly for a copy in another folder.
  Offer to keep it on, which points it at the installed copy. }
procedure CurPageChanged(CurPageID: Integer);
begin
  if (CurPageID = wpSelectTasks) and not WizardSilent and not TasksPageSeen then
  begin
    TasksPageSeen := True;
    if RegValueExists(HKEY_CURRENT_USER, RunKey, RunValue) then
      WizardSelectTasks('autostart')
    else
      WizardSelectTasks('!autostart');
  end;
end;

{ Clearing the checkbox turns Start with Windows off. Silent installs do not
  show the checkbox, so they leave an existing entry alone. }
procedure CurStepChanged(CurStep: TSetupStep);
begin
  if (CurStep = ssPostInstall) and TasksPageSeen and not WizardIsTaskSelected('autostart') then
    RegDeleteValue(HKEY_CURRENT_USER, RunKey, RunValue);
end;

{ The entry can also be created from the tray menu, so remove it here instead of
  with a registry flag, and only when it starts the copy being uninstalled. }
procedure CurUninstallStepChanged(CurUninstallStep: TUninstallStep);
var
  Command: String;
begin
  if (CurUninstallStep = usUninstall) and
     RegQueryStringValue(HKEY_CURRENT_USER, RunKey, RunValue, Command) and
     (Pos(Lowercase('"' + ExpandConstant('{app}\{#AppExe}') + '"'), Lowercase(Command)) = 1) then
    RegDeleteValue(HKEY_CURRENT_USER, RunKey, RunValue);
end;
