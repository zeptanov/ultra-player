; Ultra installer (Inno Setup 6, UTF-8 с BOM)
; Устанавливается для текущего пользователя в %LOCALAPPDATA%\Programs\Ultra без UAC,
; обновляет предыдущую версию поверх (тот же AppId), закрывает запущенную копию и
; перезапускает её после установки. Старая версия из Program Files (установщик 1.0–1.2)
; удаляется автоматически.

#define MyAppName "Ultra"
#define MyAppVersion "1.3.20"
#define MyAppPublisher "Ultra"
#define MyAppExeName "Ultra.exe"
#define MyAppId "{7C4B8E62-5B93-4C0E-9F1D-2A6D8E4A1C37}"

[Setup]
AppId={{7C4B8E62-5B93-4C0E-9F1D-2A6D8E4A1C37}
AppName={#MyAppName}
AppVersion={#MyAppVersion}
AppVerName={#MyAppName} {#MyAppVersion}
AppPublisher={#MyAppPublisher}
AppComments=Быстрый медиаплеер: видео, музыка и онлайн-видео
VersionInfoVersion={#MyAppVersion}.0
VersionInfoProductName={#MyAppName}
VersionInfoProductVersion={#MyAppVersion}
VersionInfoCompany={#MyAppPublisher}
VersionInfoDescription=Ultra — медиаплеер

OutputDir=..\dist\installer
OutputBaseFilename=Ultra-{#MyAppVersion}-Setup

; Установка для текущего пользователя без прав администратора
DefaultDirName={localappdata}\Programs\{#MyAppName}
DefaultGroupName={#MyAppName}

; Разрешаем выбрать папку установки и папку в меню Пуск
DisableDirPage=no
DisableProgramGroupPage=no

; НЕ требуем права администратора
PrivilegesRequired=lowest
PrivilegesRequiredOverridesAllowed=commandline

; Информация об установленном приложении
UninstallDisplayName={#MyAppName}
UninstallDisplayIcon={app}\{#MyAppExeName}
Uninstallable=yes

; Иконка установщика
SetupIconFile=..\assets\ultra.ico

; Современный интерфейс
WizardStyle=modern

; Не добавлять приложение в автозапуск
DisableStartupPrompt=yes

; x64
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible

; Закрыть запущенную копию Ultra перед заменой файлов (обновление «поверх»)
CloseApplications=yes
RestartApplications=no
CloseApplicationsFilter=*.exe,*.dll

; Сжатие
Compression=lzma2/max
SolidCompression=yes

[Languages]
Name: "russian"; MessagesFile: "compiler:Languages\Russian.isl"

[Tasks]
Name: "desktopicon"; Description: "Создать ярлык на рабочем столе"; GroupDescription: "Дополнительные ярлыки:"; Flags: unchecked
Name: "startmenuicon"; Description: "Создать ярлык в меню Пуск"; GroupDescription: "Дополнительные ярлыки:"; Flags: checkedonce

[Files]
Source: "..\dist\Ultra\Ultra.exe"; DestDir: "{app}"; Flags: ignoreversion
Source: "..\dist\Ultra\Ultra.exe.config"; DestDir: "{app}"; Flags: ignoreversion
Source: "..\dist\Ultra\libmpv-2.dll"; DestDir: "{app}"; Flags: ignoreversion
Source: "..\dist\Ultra\tinyasr.dll"; DestDir: "{app}"; Flags: ignoreversion
Source: "..\dist\Ultra\models\en-ru-uk.tzf"; DestDir: "{app}\models"; Flags: ignoreversion
Source: "..\dist\Ultra\models\silero_vad.onnx"; DestDir: "{app}\models"; Flags: ignoreversion
Source: "..\dist\Ultra\models\tinylid.bin"; DestDir: "{app}\models"; Flags: ignoreversion
Source: "..\dist\Ultra\models\tinypar.tpar"; DestDir: "{app}\models"; Flags: ignoreversion
Source: "..\dist\Ultra\yt-dlp\yt-dlp.exe"; DestDir: "{app}\yt-dlp"; Flags: ignoreversion
Source: "..\tools\mcp-server.mjs"; DestDir: "{app}\mcp"; Flags: ignoreversion
Source: "..\tools\package.json"; DestDir: "{app}\mcp"; Flags: ignoreversion

[Icons]
Name: "{autodesktop}\{#MyAppName}"; Filename: "{app}\{#MyAppExeName}"; WorkingDir: "{app}"; Tasks: desktopicon
Name: "{group}\{#MyAppName}"; Filename: "{app}\{#MyAppExeName}"; WorkingDir: "{app}"; Tasks: startmenuicon
Name: "{group}\Удалить {#MyAppName}"; Filename: "{uninstallexe}"

[Run]
Filename: "{app}\{#MyAppExeName}"; Description: "Запустить {#MyAppName}"; Flags: nowait postinstall skipifsilent

; Тихое обновление (например, из скрипта) запускает приложение после завершения установки.
Filename: "{app}\{#MyAppExeName}"; Check: WizardSilent; Flags: nowait

[UninstallDelete]
Type: filesandordirs; Name: "{app}\yt-dlp"
Type: filesandordirs; Name: "{app}\models"

[Code]
var
  LegacyUninstaller: string;

function LegacyUninstallerPath(): string;
var
  s: string;
  p: Integer;
begin
  Result := '';
  if RegQueryStringValue(HKLM64, 'Software\Microsoft\Windows\CurrentVersion\Uninstall\{#MyAppId}_is1', 'UninstallString', s) or
     RegQueryStringValue(HKLM, 'Software\Microsoft\Windows\CurrentVersion\Uninstall\{#MyAppId}_is1', 'UninstallString', s) then
  begin
    s := Trim(s);
    if (Length(s) > 0) and (s[1] = '"') then
    begin
      Delete(s, 1, 1);
      p := Pos('"', s);
      if p > 0 then s := Copy(s, 1, p - 1);
    end
    else
    begin
      p := Pos(' ', s);
      if p > 0 then s := Copy(s, 1, p - 1);
    end;
    Result := s;
  end;
end;

function InitializeSetup(): Boolean;
begin
  Result := True;
  LegacyUninstaller := LegacyUninstallerPath();
end;

// Старая схема (1.0–1.2) ставилась в Program Files с правами администратора и писала ключ
// деинсталляции в HKLM. Перед установкой новой per-user версии удаляем её, чтобы не
// оставалось двух копий и старых ярлыков. Для автотеста можно отключить: /legacyremove=no
function PrepareToInstall(var NeedsRestart: Boolean): String;
var
  Code: Integer;
begin
  Result := '';
  if CompareText(ExpandConstant('{param:legacyremove|yes}'), 'no') = 0 then Exit;
  if LegacyUninstaller = '' then Exit;
  if not FileExists(LegacyUninstaller) then Exit;
  try
    if not ShellExec('runas', LegacyUninstaller, '/VERYSILENT /SUPPRESSMSGBOXES /NORESTART', '', SW_HIDE, ewWaitUntilTerminated, Code) then
    begin
      Result := 'Не удалось запустить деинсталлятор предыдущей версии Ultra. Удалите её через «Установленные приложения» и повторите установку.';
      Exit;
    end;
  except
    Result := 'Для удаления предыдущей версии Ultra из Program Files нужны права администратора. Подтвердите запрос UAC или удалите старую версию через «Установленные приложения».';
    Exit;
  end;
  if Code <> 0 then
    Result := 'Деинсталлятор предыдущей версии Ultra завершился с ошибкой (' + IntToStr(Code) + '). Удалите её через «Установленные приложения» и повторите установку.';
end;
