; Orion Monitor - Inno Setup installer script
; Packages the self-contained win-x64 build from the installed app dir.
; Installs to the per-user LocalAppData (no admin needed to install).
; All project paths derive from this script's own location (ISPP's SourcePath), so the
; build is reproducible from any machine that clones the repo. Override any path
; with /D<Name>=<value> on the ISCC command line if a tree ever moves.

#define MyAppName    "Orion Monitor"
#ifndef MyAppVersion
  #define MyAppVersion "1.8.1"
#endif
#define MyAppPublisher "Orion Watches"
#define MyAppExeName "OrionMonitor.exe"
#ifndef MyAppSource
  #define MyAppSource  "D:\Orion Monitor"
#endif
#ifndef MyAppProject
  ; SourcePath is the ISPP predefined variable holding the directory of the
  ; root script file. (Beware: __PATHFILENAME__/__DIR__ are empty for the
  ; root script itself, so they are NOT usable here.) Predefined variables
  ; must be used as bare identifiers -- ISPP does not interpolate them
  ; inside quoted strings.
  #define MyAppProject SourcePath
#endif
; Official PawnIO sensor driver installer (github.com/namazso/PawnIO.Setup).
; Bundled so the setup can offer to install it when missing — without it,
; CPU/RAM temperature sensors read as "n/a" on the target machine.
#ifndef PawnIOInstaller
  ; Note: {#...} cannot appear inside a quoted literal (no interpolation);
  ; build the path with ISPP string concatenation instead.
  #define PawnIOInstaller SourcePath + "\vendor\PawnIO_setup-2.2.0.exe"
#endif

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
OutputDir={#MyAppProject}\installer
OutputBaseFilename=OrionMonitorSetup-{#MyAppVersion}
SetupIconFile={#MyAppProject}\orion.ico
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
Source: "{#MyAppProject}\README.md"; DestDir: "{app}"; Flags: ignoreversion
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
// ---------------------------------------------------------------------------
// Running-instance detection
// ---------------------------------------------------------------------------
// tasklist alone cannot be used for detection: it exits with code 0 even when
// the filter matches nothing. We therefore pipe its output to `find` and use
// find's exit code instead (0 = found, 1 = not found). Searching for the
// executable's own name keeps this working on any Windows display language.
function IsProcRunning(ProcName: string): Boolean;
var
  RC: Integer;
begin
  Result := False;
  if Exec(ExpandConstant('{cmd}'),
      '/c ' + ExpandConstant('{sys}') + '\tasklist.exe /FI "IMAGENAME eq ' + ProcName + '" /NH | ' +
      ExpandConstant('{sys}') + '\find.exe "' + ProcName + '" >nul',
      '', SW_HIDE, ewWaitUntilTerminated, RC) then
    Result := (RC = 0);
end;

// Closes every running instance of the app: first a graceful close request
// (taskkill without /F sends WM_CLOSE, letting the app save its settings),
// escalating to a force kill only if the process is still alive afterwards.
// Aborts the installation if the process cannot be closed (e.g. it is running
// elevated while the installer is not).
procedure CloseRunningInstances(ProcName: string);
var
  RC: Integer;
begin
  Exec(ExpandConstant('{sys}\taskkill.exe'), '/IM ' + ProcName, '', SW_HIDE, ewWaitUntilTerminated, RC);
  Sleep(1000);
  // (graceful close first; force-kill below only if the process survives)
  if IsProcRunning(ProcName) then begin
    Exec(ExpandConstant('{sys}\taskkill.exe'), '/F /IM ' + ProcName, '', SW_HIDE, ewWaitUntilTerminated, RC);
    Sleep(500);
  end;
  if IsProcRunning(ProcName) then begin
    MsgBox('Orion Monitor could not be closed automatically.' #13#13 +
           'It may be running with administrator rights, which this installer is not allowed to close.' #13#13 +
           'Please close it manually (check the system tray), then run the installer again.',
           mbError, MB_OK);
    Abort;
  end;
end;

// ---------------------------------------------------------------------------
// PawnIO sensor driver
// ---------------------------------------------------------------------------
// PawnIO is the kernel driver the sensor library uses for CPU/RAM temperature.
// Detection: its service registration under HKLM\SYSTEM\CurrentControlSet\Services.
function PawnIOInstalled: Boolean;
begin
  Result := RegKeyExists(HKEY_LOCAL_MACHINE, 'SYSTEM\CurrentControlSet\Services\PawnIO');
  if not Result then
    Result := FileExists(ExpandConstant('{sys}\PawnIOLib.dll'));
end;

// Launches the bundled PawnIO setup and waits for it to finish.
//
// PawnIO installs a kernel-mode driver, so its own manifest requests elevation
// (requireAdministrator). This installer runs per-user (PrivilegesRequired=
// lowest), i.e. without elevation, and a plain Exec of an elevation-required
// program from a non-elevated process fails outright: CreateProcess cannot
// raise the UAC prompt on its own. ShellExecAsOriginalUser with the 'runas'
// verb goes through ShellExecuteEx instead, which makes Windows show the
// elevation prompt. So: try the direct launch first (it succeeds when this
// installer happens to be elevated already), then fall back to the elevated
// launch.
function LaunchPawnIOSetup(var ExitCode: Integer): Boolean;
begin
  Result := Exec(ExpandConstant('{tmp}\PawnIO_setup-2.2.0.exe'), '', '', SW_SHOWNORMAL, ewWaitUntilTerminated, ExitCode);
  if not Result then
    Result := ShellExecAsOriginalUser('runas', ExpandConstant('{tmp}\PawnIO_setup-2.2.0.exe'), '', '',
                SW_SHOWNORMAL, ewWaitUntilTerminated, ExitCode);
end;

procedure OfferPawnIOInstall;
var
  ResultCode: Integer;
begin
  if WizardSilent then Exit;
  if MsgBox('Orion Monitor uses a small, official sensor driver called PawnIO ' #13#10 +
            'to read CPU and memory temperatures.' #13#13 +
            'It does not appear to be installed on this PC.' #13#13 +
            'Installing the driver needs administrator permission (Windows will ask).' #13#13 +
            'Install the sensor driver now?', mbConfirmation, MB_YESNO or MB_DEFBUTTON1) = IDYES then
  begin
    ExtractTemporaryFile('PawnIO_setup-2.2.0.exe');

    if not LaunchPawnIOSetup(ResultCode) then
    begin
      // Could not be started at all (elevation declined, or security software
      // blocked it). Offer the manual route instead of a dead end.
      if MsgBox('Could not start the PawnIO installer.' #13#13 +
                'CPU and memory temperatures stay unavailable until the sensor driver is installed.' #13#13 +
                'Open the download page so it can be installed manually?',
                mbConfirmation, MB_YESNO or MB_DEFBUTTON1) = IDYES then
      begin
        ResultCode := 0;
        ShellExecAsOriginalUser('open', 'https://github.com/namazso/PawnIO.Setup/releases', '', '',
          SW_SHOWNORMAL, ewNoWait, ResultCode);
      end;
      Exit;
    end;

    if ResultCode <> 0 then
    begin
      MsgBox('The PawnIO installer finished with an error (code ' + IntToStr(ResultCode) + ').', mbError, MB_OK);
      if not MsgBox('CPU and memory temperatures will stay unavailable without the sensor driver.' #13#13 +
                    'Try installing it again now?', mbConfirmation, MB_YESNO or MB_DEFBUTTON1) = IDYES then
        Exit;
      if LaunchPawnIOSetup(ResultCode) and (ResultCode = 0) then
        Exit;
      MsgBox('You can install the sensor driver any time from github.com/namazso/PawnIO.Setup.', mbInformation, MB_OK);
    end;
    // ResultCode 0 (driver installed) → continue silently.
  end;
end;

procedure CurStepChanged(CurStep: TSetupStep);
begin
  if CurStep <> ssInstall then Exit;

  // 1) An older copy of the app may still be running; its files are locked
  //    while it runs. Detect and close (or ask the user to close) it before
  //    any files are replaced.
  if IsProcRunning('OrionMonitor.exe') then
  begin
    if WizardSilent then
      CloseRunningInstances('OrionMonitor.exe')
    else begin
      if MsgBox('Orion Monitor is currently running.' #13#13 +
                'It needs to be closed so the updated files can replace it.' #13#13 +
                'Close it now?', mbConfirmation, MB_YESNO or MB_DEFBUTTON1) = IDYES then
        CloseRunningInstances('OrionMonitor.exe')
      else begin
        MsgBox('The installation will now stop.' #13#13 +
               'Please close Orion Monitor (check the system tray) and run the installer again.',
               mbInformation, MB_OK);
        Abort;
      end;
    end;
  end;

  // 2) Offer to install the PawnIO sensor driver when it is missing.
  // NOTE: 1.4.0–1.4.2 attached this check to a nonexistent event name
  // ("CurStepPressed"), so the prompt never appeared for anyone. It is
  // wired to the real CurStepChanged event here.
  if not PawnIOInstalled then
    OfferPawnIOInstall;
end;