#define AppName "GestãoPro"
#define AppVersion "0.1.0"
#define AppPublisher "Atualize o nome do publicador antes de distribuir"
#define AppExeName "GestaoPro.Desktop.exe"

[Setup]
AppId={{1F4D6C8A-8B51-4C5A-9B9A-208BA2F09112}}
AppName={#AppName}
AppVersion={#AppVersion}
AppPublisher={#AppPublisher}
DefaultDirName={localappdata}\Programs\GestaoPro
DefaultGroupName={#AppName}
PrivilegesRequired=lowest
OutputDir=..\artifacts\installer
OutputBaseFilename=GestaoPro-Setup-{#AppVersion}-win-x64
ArchitecturesInstallIn64BitMode=x64
Uninstallable=yes
CloseApplications=yes
RestartApplications=no
SolidCompression=yes
WizardStyle=modern

[Files]
Source: "..\artifacts\GestaoPro-win-x64\*"; DestDir: "{app}"; Flags: ignoreversion recursesubdirs createallsubdirs

[Icons]
Name: "{userprograms}\{#AppName}"; Filename: "{app}\{#AppExeName}"
Name: "{autodesktop}\{#AppName}"; Filename: "{app}\{#AppExeName}"; Tasks: desktopicon

[Tasks]
Name: "desktopicon"; Description: "Criar atalho na área de trabalho"; GroupDescription: "Atalhos:"
