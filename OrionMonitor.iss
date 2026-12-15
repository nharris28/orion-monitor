; Orion Monitor - Inno Setup installer script
; Packages the self-contained win-x64 build from D:\Orion Monitor.
; Installs to the per-user LocalAppData (no admin needed to install).

#define MyAppName    "Orion Monitor"
#define MyAppVersion "1.4.2"
#define MyAppPublisher "Orion Watches"
#define MyAppExeName "OrionMonitor.exe"
#ifndef MyAppSource
  #define MyAppSource  "D:\Orion Monitor"
#endif
#define MyAppProject "D:\AI projects\HwMonitor"
; Official PawnIO sensor driver installer (github.com/namazso/PawnIO.Setup).
; Bundled so the setup can offer to install it when missing — without it,
; CPU/RAM temperature sensors read as "n/a" on the target machine.
#define PawnIOInstaller "D:\AI projects\HwMonitor\vendor\PawnIO_setup-2.2.0.exe"

[Setup]
; NOTE: a fixed AppId keeps upgrades/uninstall working across reinstalls.
AppId={{c70d7fe4-84cc-403d-b47d-2cb82697d18a}
AppName={#MyAppName}
AppVersion={#MyAppVersion}
AppVerName={#MyAppName} {#MyAppVersion}
AppPublisher={#MyAppPublisher}
DefaultDirName={localappdata}\Orion Monitor
DefaultGroupName={#MyAppName}
DisableDirPage=auto
DisableProgramGroupPage=auto
OutputDir=D:\AI projects\HwMonitor\installer
OutputBaseFilename=OrionMonitorSetup-{#MyAppVersion}
SetupIconFile=D:\AI projects\HwMonitor\orion.ico
UninstallDisplayIcon={app}\{#MyAppExeName}
UninstallDisplayName={#MyAppName}
WizardStyle=modern
ArchitecturesAllowed=x64compatible
MinVersion=10.0
; Per-user install: no UAC required to install. The app itself still elevates
; at launch (its manifest requests administrator) to read hardware sensors.
PrivilegesRequired=lowest
PrivilegesRequiredOverridesAllowed=dialog
ShowLanguageDialog=no

[Languages]
Name: "english"; MessagesFile: "compiler:Default.isl"

[Tasks]
Name: "desktopicon"; Description: "Create a &desktop shortcut"; GroupDescription: "Additional shortcuts:"; Flags: unchecked
Name: "startup"; Description: "Start Orion Monitor at &login"; GroupDescription: "Additional options:"; Flags: unchecked

[Files]
Source: "{#MyAppSource}\*"; DestDir: "{app}"; Flags: ignoreversion recursesubdirs createallsubdirs
Source: "{#MyAppProject}\README.txt"; DestDir: "{app}"; Flags: ignoreversion
Source: "{#PawnIOInstaller}"; Flags: dontcopy

[Icons]
Name: "{group}\{#MyAppName}"; Filename: "{app}\{#MyAppExeName}"
Name: "{autodesktop}\{#MyAppName}"; Filename: "{app}\{#MyAppExeName}"; Tasks: desktopicon

[Registry]
; Optional "start at login" — a per-user Run key, removed automatically on uninstall.
Root: HKCU; Subkey: "Software\Microsoft\Windows\CurrentVersion\Run"; ValueType: string; ValueName: "OrionMonitor"; ValueData: """{app}\OrionMonitor.exe"""; Tasks: startup

[Run]
Filename: "{app}\{#MyAppExeName}"; Description: "Launch {#MyAppName}"; Flags: nowait postinstall skipifsilent

[Code]
// PawnIO is the kernel driver the sensor library uses for CPU/RAM temperature.
// Detection: its service registration under HKLM\SYSTEM\CurrentControlSet\Services.
function PawnIOInstalled: Boolean;
begin
  Result := RegKeyExists(HKEY_LOCAL_MACHINE, 'SYSTEM\CurrentControlSet\Services\PawnIO');
  if not Result then
    Result := FileExists(ExpandConstant('{sys}\PawnIOLib.dll'));
end;

procedure CurStepPressed(Step: TSetupStep);
var
  ResultCode: Integer;
begin
  if (Step = ssInstall) and not PawnIOInstalled then
  begin
    if WizardSilent then Exit;
    if MsgBox('Orion Monitor uses a small, official sensor driver called PawnIO ' #13#10 +
               'to read CPU and memory temperatures.' #13#13 #13#10 +
               'It does not appear to be installed on this PC.' #13#13 +
               'Install the sensor driver now?', mbConfirmation, MB_YESNO or MB_DEFBUTTON1) = IDYES then
    begin
      ExtractTemporaryFile('PawnIO_setup-2.2.0.exe');
      if not Exec(ExpandConstant('{tmp}\PawnIO_setup-2.2.0.exe'), '', '', SW_SHOWNORMAL, ewWaitUntilTerminated, ResultCode) then
        MsgBox('Could not start the PawnIO installer.' #13#13 #13#10 +
               'You can install it manually from github.com/namazso/PawnIO.Setup — ' #13#10 +
               'CPU and memory temperatures stay unavailable until it is installed.',
               mbError, MB_OK)
      else if ResultCode <> 0 then
      begin
        MsgBox('The PawnIO installer finished with an error (code ' + IntToStr(ResultCode) + ').', mbError, MB_OK);
        if not MsgBox('CPU and memory temperatures will stay unavailable without the sensor driver.' #13#13 +
                      'Try installing it again now?', mbConfirmation, MB_YESNO or MB_DEFBUTTON1) = IDYES then
          Exit;
        if Exec(ExpandConstant('{tmp}\PawnIO_setup-2.2.0.exe'), '', '', SW_SHOWNORMAL, ewWaitUntilTerminated, ResultCode) and (ResultCode = 0) then
          Exit;
        MsgBox('You can install the sensor driver any time from github.com/namazso/PawnIO.Setup.', mbInformation, MB_OK);
      end;
      // ResultCode 0 (driver installed) → continue silently.
    end;
  end;
end;
