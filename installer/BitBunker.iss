; Inno Setup for BitBunker. The free WinFsp driver is not part of it: the app installs it when a drive letter is first needed,
; and it stays in Windows after an uninstall (other programs may use it).
; At the start it asks: install only for me (no administrator, in %LOCALAPPDATA%\Programs, the default)
; or for all users (administrator, in Program Files). Command line: /CURRENTUSER or /ALLUSERS.
; The app updates itself by replacing its files in this folder (it downloads the portable release file
; by its exact name, never the Setup), so in an all-users install the folder is made writable for users.
#ifndef AppVersion
  #define AppVersion "1.0.0"
#endif
#ifndef SourceDir
  #define SourceDir "..\dist\clean"
#endif

[Setup]
AppId={{68055938-88CA-5309-A8EA-D81848849105}
AppName=BitBunker
AppVersion={#AppVersion}
AppVerName=BitBunker {#AppVersion}
AppPublisher=polemarxos
AppPublisherURL=https://polemarxos.github.io/app/bitbunker/
AppSupportURL=https://github.com/polemarxos/BitBunker/issues
DefaultDirName={autopf}\BitBunker
DefaultGroupName=BitBunker
DisableProgramGroupPage=yes
PrivilegesRequired=lowest
PrivilegesRequiredOverridesAllowed=dialog commandline
UsePreviousPrivileges=yes
OutputDir=..\dist
OutputBaseFilename=BitBunker-Setup-{#AppVersion}
SetupIconFile=..\BitBunker\app.ico
UninstallDisplayIcon={app}\BitBunker.exe
Compression=lzma2/max
SolidCompression=yes
WizardStyle=modern
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
CloseApplications=yes
; the app holds this while it runs; Setup asks to close it, so open vaults are locked first
AppMutex=BitBunker_SingleInstance
RestartApplications=no

[Languages]
#if FileExists(CompilerPath + "Languages\Unofficial\Greek.isl")
Name: "greek"; MessagesFile: "compiler:Languages\Unofficial\Greek.isl"
#elif FileExists(CompilerPath + "Languages\Greek.isl")
Name: "greek"; MessagesFile: "compiler:Languages\Greek.isl"
#endif
Name: "english"; MessagesFile: "compiler:Default.isl"

[Tasks]
Name: "desktopicon"; Description: "{cm:CreateDesktopIcon}"; GroupDescription: "{cm:AdditionalIcons}"

[Dirs]
; Self-update writes here, also in an all-users install.
Name: "{app}"; Permissions: users-modify

[Files]
Source: "{#SourceDir}\*"; DestDir: "{app}"; Flags: ignoreversion recursesubdirs createallsubdirs

[UninstallDelete]
; Files the app made itself (update leftovers, downloaded tools, settings, logs)
Type: files; Name: "{app}\BitBunker*.old*"
Type: files; Name: "{app}\*.old.exe"
Type: filesandordirs; Name: "{app}\tools"
; portable mode: settings and log next to the app
Type: filesandordirs; Name: "{app}\data"
Type: files; Name: "{app}\BitBunker.portable"

[Icons]
Name: "{group}\BitBunker"; Filename: "{app}\BitBunker.exe"
Name: "{group}\{cm:UninstallProgram,BitBunker}"; Filename: "{uninstallexe}"
Name: "{autodesktop}\BitBunker"; Filename: "{app}\BitBunker.exe"; Tasks: desktopicon

[UninstallRun]
; takes away the entry for starting with Windows
Filename: "{app}\BitBunker.exe"; Parameters: "--uninstall"; Flags: runhidden waituntilterminated; RunOnceId: "BitBunkerUninstall"

[Run]
Filename: "{app}\BitBunker.exe"; Description: "{cm:LaunchProgram,BitBunker}"; Flags: nowait postinstall skipifsilent shellexec
