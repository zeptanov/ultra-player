; Ultra installer (Inno Setup 5, ANSI/CP1251)

#define MyAppName "Ultra"
#define MyAppVersion "1.2.0"
#define MyAppPublisher "Ultra"
#define MyAppExeName "Ultra.exe"

[Setup]
AppId={{7C4B8E62-5B93-4C0E-9F1D-2A6D8E4A1C37}
AppName={#MyAppName}
AppVersion={#MyAppVersion}
AppVerName={#MyAppName} {#MyAppVersion}
AppPublisher={#MyAppPublisher}
DefaultDirName={pf}\Ultra
DefaultGroupName={#MyAppName}
DisableProgramGroupPage=yes
AllowNoIcons=yes
OutputDir=..\dist\installer
OutputBaseFilename=Ultra-{#MyAppVersion}-Setup
SetupIconFile=..\assets\ultra.ico
UninstallDisplayIcon={app}\Ultra.exe
UninstallDisplayName={#MyAppName}
Compression=lzma
SolidCompression=yes
ArchitecturesInstallIn64BitMode=x64
MinVersion=6.1
PrivilegesRequired=admin
CloseApplications=yes
WizardSmallImageFile=..\assets\wizard-small.bmp
WizardImageFile=..\assets\wizard-big.bmp

[Languages]
Name: "russian"; MessagesFile: "compiler:Languages\Russian.isl"
Name: "english"; MessagesFile: "compiler:Default.isl"

[Tasks]
Name: "desktopicon"; Description: "Создать ярлык на рабочем столе"; GroupDescription: "Дополнительные значки:"; Flags: unchecked

[Files]
Source: "..\dist\Ultra\Ultra.exe"; DestDir: "{app}"; Flags: ignoreversion
Source: "..\dist\Ultra\Ultra.exe.config"; DestDir: "{app}"; Flags: ignoreversion
Source: "..\dist\Ultra\libmpv-2.dll"; DestDir: "{app}"; Flags: ignoreversion
Source: "..\dist\Ultra\yt-dlp\yt-dlp.exe"; DestDir: "{app}\yt-dlp"; Flags: ignoreversion

[Icons]
Name: "{group}\Ultra"; Filename: "{app}\{#MyAppExeName}"; IconFilename: "{app}\{#MyAppExeName}"
Name: "{group}\Удалить Ultra"; Filename: "{uninstallexe}"
Name: "{commondesktop}\Ultra"; Filename: "{app}\{#MyAppExeName}"; IconFilename: "{app}\{#MyAppExeName}"; Tasks: desktopicon

[Run]
Filename: "{app}\{#MyAppExeName}"; Description: "Запустить Ultra"; Flags: nowait postinstall skipifsilent

[UninstallDelete]
Type: filesandordirs; Name: "{app}\yt-dlp"


