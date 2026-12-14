#define AppName "WorldDesk"
#ifndef AppVersion
  #define AppVersion "1.0.0"
#endif
#define AppPublisher "yqx1412"
#define AppURL "https://github.com/yqx1412/worlddesk"
#define AppExe "WorldDesk.exe"

; Override these from the CLI:
;   ISCC /DAppVersion=1.2.0 /DSrcDir=path\to\publish /DOutputDir=path\to\out /DArchLabel=arm64 /DArchMode=arm64
#ifndef SrcDir
  #define SrcDir "D:\dev\wallpaper\src\WorldDesk\bin\Release\net8.0-windows10.0.19041.0\win-x64\publish"
#endif
#ifndef OutputDir
  #define OutputDir "D:\dev\wallpaper\src\Installer\out"
#endif
#ifndef ArchLabel
  #define ArchLabel "x64"
#endif
#ifndef ArchMode
  #define ArchMode "x64compatible"
#endif

[Setup]
AppId={{A1B2C3D4-E5F6-7890-ABCD-EF1234567890}
AppName={#AppName}
AppVersion={#AppVersion}
AppPublisherURL={#AppURL}
AppSupportURL={#AppURL}
AppUpdatesURL={#AppURL}/releases
DefaultDirName={autopf}\{#AppName}
DefaultGroupName={#AppName}
AllowNoIcons=yes
OutputDir={#OutputDir}
OutputBaseFilename=WorldDesk_Setup_{#AppVersion}_{#ArchLabel}
Compression=lzma2/ultra64
SolidCompression=yes
WizardStyle=modern
PrivilegesRequired=lowest
SetupIconFile=SetupIcon.ico
ArchitecturesInstallIn64BitMode={#ArchMode}
MinVersion=10.0.19041
UninstallDisplayIcon={app}\{#AppExe}

[Languages]
Name: "english"; MessagesFile: "compiler:Default.isl"

[Tasks]
Name: "desktopicon";   Description: "Create a &desktop shortcut"; GroupDescription: "Additional icons:"
Name: "startupentry";  Description: "Start &WorldDesk with Windows";   GroupDescription: "Startup:"

[Files]
; App binaries + runtime
Source: "{#SrcDir}\*"; DestDir: "{app}"; Flags: ignoreversion recursesubdirs createallsubdirs

[Icons]
Name: "{group}\{#AppName}";           Filename: "{app}\{#AppExe}"
Name: "{group}\Uninstall {#AppName}"; Filename: "{uninstallexe}"
; {autodesktop} = the user's own Desktop for a per-user (non-admin) install.
; {commondesktop} is the Public Desktop, which needs admin and made the
; shortcut save fail with "IPersistFile::Save failed; code 0x80070005".
Name: "{autodesktop}\{#AppName}";     Filename: "{app}\{#AppExe}"; Tasks: desktopicon

[Registry]
; Auto-start with Windows (matches the in-app toggle so they stay in sync)
Root: HKCU; Subkey: "Software\Microsoft\Windows\CurrentVersion\Run"; \
  ValueType: string; ValueName: "{#AppName}"; \
  ValueData: """{app}\{#AppExe}"""; \
  Flags: uninsdeletevalue; Tasks: startupentry

[Run]
; runasoriginaluser: if Setup was elevated anyway, don't start the wallpaper
; as admin (an elevated instance can't be closed by the next non-admin install).
Filename: "{app}\{#AppExe}"; Description: "Launch {#AppName}"; Flags: nowait postinstall skipifsilent runasoriginaluser

[UninstallRun]
; Kill the process before uninstalling
Filename: "taskkill.exe"; Parameters: "/f /im {#AppExe}"; Flags: runhidden; RunOnceId: "KillApp"

[Code]
// Check for WebView2 runtime; warn if missing
function InitializeSetup(): Boolean;
var
  ver: String;
begin
  Result := True;
  if not RegQueryStringValue(HKLM,
    'SOFTWARE\WOW6432Node\Microsoft\EdgeUpdate\Clients\{F3017226-FE2A-4295-8BDF-00C3A9A7E4C5}',
    'pv', ver) then
  begin
    if MsgBox('Microsoft WebView2 Runtime was not found.' + #13#10 +
              'WorldDesk needs it to display worlds.' + #13#10#13#10 +
              'Install WebView2 Runtime from microsoft.com/edge/webview2 after setup.' + #13#10#13#10 +
              'Continue installation anyway?',
              mbConfirmation, MB_YESNO) = IDNO then
      Result := False;
  end;
end;
