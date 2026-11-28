; Compile from build.ps1; the same AppId and install location support upgrades.
#ifndef AppVersion
  #error AppVersion is required
#endif
#ifndef PublishDir
  #error PublishDir is required
#endif

[Setup]
AppId={{99AEC2D1-8B69-4697-8852-846F8B76DE73}
AppName=Колечко
AppVersion={#AppVersion}
AppPublisher=Колечко
AppPublisherURL=https://github.com/andreygulyaev00-gif/kolechko-windows
AppSupportURL=https://github.com/andreygulyaev00-gif/kolechko-windows/issues
AppUpdatesURL=https://github.com/andreygulyaev00-gif/kolechko-windows/releases
DefaultDirName={localappdata}\Programs\Kolechko
PrivilegesRequired=lowest
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
DisableProgramGroupPage=yes
OutputBaseFilename=Kolechko-Windows-x64-Setup
SetupIconFile=..\src\Kolechko\Assets\Kolechko.ico
UninstallDisplayIcon={app}\Kolechko.exe
WizardStyle=modern
Compression=lzma2
SolidCompression=yes
CloseApplications=yes

[Languages]
Name: "ru"; MessagesFile: "compiler:Languages\Russian.isl"
Name: "en"; MessagesFile: "compiler:Default.isl"

[Files]
Source: "{#PublishDir}\*"; DestDir: "{app}"; Flags: ignoreversion recursesubdirs createallsubdirs
Source: "..\LICENSE"; DestDir: "{app}"; Flags: ignoreversion
Source: "..\THIRD-PARTY-NOTICES.md"; DestDir: "{app}"; Flags: ignoreversion
Source: "..\licenses\*"; DestDir: "{app}\licenses"; Flags: ignoreversion recursesubdirs createallsubdirs

[Icons]
Name: "{userprograms}\Колечко"; Filename: "{app}\Kolechko.exe"

[Run]
Filename: "{app}\Kolechko.exe"; Description: "Открыть Колечко"; Flags: nowait postinstall skipifsilent
