; Orion Monitor - Inno Setup installer script
; Packages the self-contained win-x64 build from D:\Orion Monitor.
; Installs to the per-user LocalAppData (no admin needed to install).

#define MyAppName    "Orion Monitor"
#define MyAppVersion "1.4.0"
#define MyAppPublisher "Orion Watches"
#define MyAppExeName "OrionMonitor.exe"
#ifndef MyAppSource
  #define MyAppSource  "D:\Orion Monitor"
#endif
#define MyAppProject "D:\AI projects\HwMonitor"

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
OutputBaseFilename=OrionMonitorSetup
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

[Icons]
Name: "{group}\{#MyAppName}"; Filename: "{app}\{#MyAppExeName}"
Name: "{autodesktop}\{#MyAppName}"; Filename: "{app}\{#MyAppExeName}"; Tasks: desktopicon

[Registry]
; Optional "start at login" — a per-user Run key, removed automatically on uninstall.
Root: HKCU; Subkey: "Software\Microsoft\Windows\CurrentVersion\Run"; ValueType: string; ValueName: "OrionMonitor"; ValueData: """{app}\OrionMonitor.exe"""; Tasks: startup

[Run]
Filename: "{app}\{#MyAppExeName}"; Description: "Launch {#MyAppName}"; Flags: nowait postinstall skipifsilent
