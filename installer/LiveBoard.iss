#ifndef MyAppVersion
  #error "MyAppVersion must be defined (e.g. /DMyAppVersion=1.1.0)"
#endif
#ifndef PublishDir
  #error "PublishDir must be defined"
#endif
#ifndef OutputDir
  #error "OutputDir must be defined"
#endif

[Setup]
AppId={{B4E7C1A2-9D38-4F65-8C12-7E5A9B3D2F01}
AppName=LiveBoard
AppVersion={#MyAppVersion}
AppVerName=LiveBoard {#MyAppVersion}
AppPublisher=LiveBoard
AppPublisherURL=https://github.com/danprav04/LiveBoard
AppSupportURL=https://github.com/danprav04/LiveBoard/issues
AppUpdatesURL=https://github.com/danprav04/LiveBoard/releases
DefaultDirName={localappdata}\Programs\LiveBoard
DisableDirPage=yes
DisableProgramGroupPage=yes
PrivilegesRequired=lowest
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
OutputDir={#OutputDir}
OutputBaseFilename=LiveBoard-Setup-{#MyAppVersion}-win-x64
SetupIconFile=..\src\LiveBoard\Assets\LiveBoard.ico
UninstallDisplayIcon={app}\LiveBoard.exe
UninstallDisplayName=LiveBoard
Compression=lzma2/max
SolidCompression=yes
WizardStyle=modern
CloseApplications=yes
RestartApplications=no

[Languages]
Name: "english"; MessagesFile: "compiler:Default.isl"

[Tasks]
Name: "desktopicon"; Description: "{cm:CreateDesktopIcon}"; GroupDescription: "{cm:AdditionalIcons}"; Flags: unchecked

[Files]
Source: "{#PublishDir}\LiveBoard.exe"; DestDir: "{app}"; Flags: ignoreversion

[Icons]
Name: "{autoprograms}\LiveBoard"; Filename: "{app}\LiveBoard.exe"; Comment: "Watch a folder of images like a live distraction-free whiteboard"
Name: "{autodesktop}\LiveBoard"; Filename: "{app}\LiveBoard.exe"; Tasks: desktopicon

[Run]
Filename: "{app}\LiveBoard.exe"; Description: "Launch LiveBoard"; Flags: nowait postinstall skipifsilent
