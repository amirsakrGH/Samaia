; Samaia installer (Inno Setup 6). Per-user install: no admin rights, files under %LocalAppData%\Programs\Samaia.
; Build:  ISCC.exe /DAppVersion=1.1.0 installer\Samaia.iss   (after: dotnet publish src/Samaia.App -p:PublishProfile=win-x64)
; The app updates itself by running a newer copy of this installer with /VERYSILENT; the [Run] entry starts it again.

#ifndef AppVersion
  #error Pass the version: ISCC /DAppVersion=x.y.z installer\Samaia.iss
#endif
#ifndef Publish
  #define Publish "..\artifacts\publish\win-x64"
#endif
#define Repo "https://github.com/amirsakrGH/Samaia"

[Setup]
; Never change AppId: it is how updates find the existing installation.
AppId={{4DF9351E-F520-43C0-A977-F813512F3CF6}
AppName=Samaia
AppVerName=Samaia {#AppVersion}
AppVersion={#AppVersion}
VersionInfoVersion={#AppVersion}
AppPublisher=amirsakrGH
AppPublisherURL={#Repo}
AppSupportURL={#Repo}/issues
AppUpdatesURL={#Repo}/releases
AppCopyright=Copyright (c) 2026 amirsakrGH, CC BY-NC 4.0
DefaultDirName={localappdata}\Programs\Samaia
DisableProgramGroupPage=yes
PrivilegesRequired=lowest
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
MinVersion=10.0.19041
OutputDir=..\artifacts
OutputBaseFilename=Samaia-Setup-x64
SetupIconFile=..\src\Samaia.App\Assets\Brand\Samaia.ico
UninstallDisplayIcon={app}\Samaia.exe
UninstallDisplayName=Samaia
Compression=lzma2/ultra64
SolidCompression=yes
WizardStyle=modern dynamic
ShowLanguageDialog=auto
LanguageDetectionMethod=uilanguage
; A running Samaia is closed through the Restart Manager; the [Run] entry below starts it again, so no RM restart.
CloseApplications=yes
RestartApplications=no

[Languages]
Name: "ar"; MessagesFile: "compiler:Languages\Arabic.isl"
Name: "en"; MessagesFile: "compiler:Default.isl"

[Tasks]
Name: "desktopicon"; Description: "{cm:CreateDesktopIcon}"; GroupDescription: "{cm:AdditionalIcons}"; Flags: unchecked

[Files]
Source: "{#Publish}\Samaia.exe"; DestDir: "{app}"; Flags: ignoreversion
; LGPL libraries stay separate, replaceable files (see THIRD-PARTY-NOTICES.md).
Source: "{#Publish}\SoundTouch.Net.dll"; DestDir: "{app}"; Flags: ignoreversion
Source: "{#Publish}\TagLibSharp.dll"; DestDir: "{app}"; Flags: ignoreversion
Source: "..\LICENSE"; DestDir: "{app}"; Flags: ignoreversion
Source: "..\NOTICE.md"; DestDir: "{app}"; Flags: ignoreversion
Source: "..\THIRD-PARTY-NOTICES.md"; DestDir: "{app}"; Flags: ignoreversion
Source: "..\licenses\LGPL-2.1.txt"; DestDir: "{app}\licenses"; Flags: ignoreversion
Source: "..\src\Samaia.App\Assets\Fonts\OFL-IBM-Plex.txt"; DestDir: "{app}\licenses"; Flags: ignoreversion

[Icons]
Name: "{autoprograms}\Samaia"; Filename: "{app}\Samaia.exe"
Name: "{autodesktop}\Samaia"; Filename: "{app}\Samaia.exe"; Tasks: desktopicon

[Run]
; Also runs after a silent update (no skipifsilent), which brings the app back.
Filename: "{app}\Samaia.exe"; Description: "{cm:LaunchProgram,Samaia}"; Flags: nowait postinstall

[UninstallRun]
; Remove the per-user "Open with" registrations this exe may have made. Library, settings and history in
; %LocalAppData%\Samaia are kept, so a reinstall picks up where the user left off.
Filename: "{app}\Samaia.exe"; Parameters: "--unregister"; Flags: runhidden waituntilterminated; RunOnceId: "UnregisterFileTypes"
