; Inno Setup script (https://jrsoftware.org/isinfo.php). Build with: iscc installer\Lemnis.iss
; Run make-exe.bat first so Lemnis.exe exists next to this folder's parent (GitHub Actions does this for you, see .github/workflows/build.yml).
; The version can be passed in: iscc /DMyAppVersion=1.2.3 installer\Lemnis.iss
; Per-user install (no admin prompt). The installer runs the app once with --register-default so it shows up in Settings > Default apps,
; and with --unregister-default on uninstall to remove those entries again (ExternalLaunch.cs).
#ifndef MyAppVersion
  #define MyAppVersion "0.14.128"
#endif

[Setup]
AppName=Lemnis
AppVersion={#MyAppVersion}
AppPublisher=Lemnis
DefaultDirName={localappdata}\Programs\Lemnis
DefaultGroupName=Lemnis
PrivilegesRequired=lowest
OutputDir=..\dist
OutputBaseFilename=Lemnis-Setup
SetupIconFile=..\app.ico
UninstallDisplayIcon={app}\Lemnis.exe
Compression=lzma2
SolidCompression=yes
ArchitecturesInstallIn64BitMode=x64compatible

[Files]
Source: "..\Lemnis.exe"; DestDir: "{app}"; Flags: ignoreversion
Source: "..\THIRD-PARTY-NOTICES.txt"; DestDir: "{app}"; Flags: ignoreversion
Source: "..\DISCLAIMER-AND-PRIVACY.txt"; DestDir: "{app}"; Flags: ignoreversion

[Icons]
Name: "{group}\Lemnis"; Filename: "{app}\Lemnis.exe"
Name: "{autodesktop}\Lemnis"; Filename: "{app}\Lemnis.exe"; Tasks: desktopicon

[Tasks]
Name: "desktopicon"; Description: "Create a desktop shortcut"; Flags: unchecked

[Run]
Filename: "{app}\Lemnis.exe"; Parameters: "--register-default"; Flags: runhidden waituntilterminated
Filename: "{app}\Lemnis.exe"; Parameters: "--set-default"; Description: "Make Lemnis my default browser (opens Windows Settings)"; Flags: nowait postinstall skipifsilent
Filename: "{app}\Lemnis.exe"; Description: "Start Lemnis"; Flags: nowait postinstall skipifsilent

[UninstallRun]
Filename: "{app}\Lemnis.exe"; Parameters: "--unregister-default"; Flags: runhidden waituntilterminated; RunOnceId: "UnregisterDefault"

[UninstallDelete]
Type: files; Name: "{app}\Lemnis.previous.exe"
