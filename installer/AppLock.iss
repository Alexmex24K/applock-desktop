; ============================================================================
;  AppLock Desktop - Inno Setup script
;
;  Build with:  build\build.ps1 -Installer
;  or manually: iscc /DPublishDir=..\artifacts\publish /DRepoRoot=.. installer\AppLock.iss
;
;  Design notes:
;   - Per-user install by default (PrivilegesRequired=lowest). AppLock's whole threat model is
;     per-user, it never needs HKLM, and this avoids a UAC prompt for a tool that is supposed to
;     be unobtrusive. The user can still choose a machine-wide install.
;   - The "start with Windows" checkbox is NOT set here: AppLock manages its own Run key from
;     Settings, so having the installer write a second one would produce two competing entries.
;   - Uninstall removes the program files and the Run key, and *offers* to remove the user data
;     (which contains the PIN). It never deletes it silently.
; ============================================================================

#ifndef PublishDir
  #define PublishDir "..\artifacts\publish"
#endif

#ifndef RepoRoot
  #define RepoRoot ".."
#endif

#define AppName        "AppLock Desktop"
#define AppShortName   "AppLock"
#define AppVersion     "1.0.0"
#define AppPublisher   "AppLock"
#define AppExeName     "AppLock.exe"

[Setup]
AppId={{7F4C1E2A-9B36-4D58-A0C7-5E1D8B2F3A64}
AppName={#AppName}
AppVersion={#AppVersion}
AppVerName={#AppName} {#AppVersion}
AppPublisher={#AppPublisher}
VersionInfoVersion={#AppVersion}

DefaultDirName={autopf}\{#AppShortName}
DefaultGroupName={#AppShortName}
DisableProgramGroupPage=yes
DisableDirPage=no
AllowNoIcons=yes

; Per-user by default: no UAC prompt, matching AppLock's per-user scope.
PrivilegesRequired=lowest
; "commandline" as well as "dialog": deploying to several machines means /ALLUSERS or
; /CURRENTUSER on a silent command line, and without it those switches are ignored.
PrivilegesRequiredOverridesAllowed=dialog commandline

OutputDir={#RepoRoot}\artifacts\installer
OutputBaseFilename=AppLock-{#AppVersion}-setup
SetupIconFile={#RepoRoot}\src\AppLock.App\Assets\applock.ico
UninstallDisplayIcon={app}\{#AppExeName}
UninstallDisplayName={#AppName}

Compression=lzma2/max
SolidCompression=yes
WizardStyle=modern

ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
MinVersion=10.0.17763

; A production release must be signed. Uncomment and provide a certificate:
; SignTool=signtool sign /fd sha256 /tr http://timestamp.digicert.com /td sha256 /a $f

[Languages]
Name: "spanish"; MessagesFile: "compiler:Languages\Spanish.isl"
Name: "english"; MessagesFile: "compiler:Default.isl"

[CustomMessages]
spanish.AutoStartTask=Iniciar {#AppShortName} automáticamente con Windows
spanish.DesktopIconTask=Crear un acceso directo en el escritorio
spanish.LaunchAfterInstall=Ejecutar {#AppName}
spanish.RemoveDataTitle=Eliminar datos de usuario
spanish.RemoveDataPrompt=¿Desea eliminar también su configuración y su PIN?%n%nSi elige "No", sus aplicaciones protegidas y su PIN se conservarán para una futura reinstalación.
spanish.StillRunning={#AppShortName} está en ejecución. Ciérrelo desde el icono de la bandeja del sistema antes de continuar.
spanish.ScopeMismatch=Ya existe una instalación de {#AppShortName} para TODOS LOS USUARIOS en:%n%n    %1%n%nEstá a punto de instalar una copia separada sólo para su usuario, y quedarían las dos.%n%nPara actualizar la instalación existente, cancele y vuelva a ejecutar el instalador como administrador (clic derecho, Ejecutar como administrador).%n%n¿Desea continuar de todos modos y crear una segunda copia?

english.AutoStartTask=Start {#AppShortName} automatically with Windows
english.DesktopIconTask=Create a desktop shortcut
english.LaunchAfterInstall=Run {#AppName}
english.RemoveDataTitle=Remove user data
english.RemoveDataPrompt=Do you also want to remove your settings and your PIN?%n%nIf you choose "No", your protected applications and PIN are kept for a future reinstall.
english.StillRunning={#AppShortName} is running. Close it from the system tray icon before continuing.
english.ScopeMismatch=An all-users installation of {#AppShortName} already exists at:%n%n    %1%n%nYou are about to install a separate copy for your user only, leaving both in place.%n%nTo update the existing installation, cancel and run the installer as administrator.%n%nContinue anyway and create a second copy?

[Tasks]
Name: "autostart"; Description: "{cm:AutoStartTask}"; GroupDescription: "{cm:AdditionalIcons}"
Name: "desktopicon"; Description: "{cm:DesktopIconTask}"; GroupDescription: "{cm:AdditionalIcons}"; Flags: unchecked

[Files]
; The published output is self-contained and single-file, so this is one executable plus docs.
Source: "{#PublishDir}\{#AppExeName}"; DestDir: "{app}"; Flags: ignoreversion
Source: "{#PublishDir}\*.dll";         DestDir: "{app}"; Flags: ignoreversion skipifsourcedoesntexist
Source: "{#RepoRoot}\docs\*.md";       DestDir: "{app}\docs"; Flags: ignoreversion skipifsourcedoesntexist
Source: "{#RepoRoot}\README.md";       DestDir: "{app}"; Flags: ignoreversion skipifsourcedoesntexist

[Icons]
Name: "{group}\{#AppName}"; Filename: "{app}\{#AppExeName}"

; createonlyiffileexists, y no por elegancia: esto apunta a una *carpeta*, y si no está ahí en ese
; instante -documentación omitida, o un menú Inicio redirigido a una ubicación de red que no
; responde- Inno aborta la instalación entera con "no se puede encontrar la ruta especificada".
; Un acceso directo a la documentación no vale una instalación fallida.
Name: "{group}\Documentación"; Filename: "{app}\docs"; Flags: createonlyiffileexists

Name: "{autodesktop}\{#AppName}"; Filename: "{app}\{#AppExeName}"; Tasks: desktopicon

[Registry]
; Written only when the user ticks the task. AppLock's Settings screen owns this key afterwards.
Root: HKCU; Subkey: "Software\Microsoft\Windows\CurrentVersion\Run"; \
    ValueType: string; ValueName: "AppLock"; ValueData: """{app}\{#AppExeName}"" --silent"; \
    Flags: uninsdeletevalue; Tasks: autostart

[Run]
Filename: "{app}\{#AppExeName}"; Description: "{cm:LaunchAfterInstall}"; \
    Flags: nowait postinstall skipifsilent

[UninstallDelete]
Type: dirifempty; Name: "{app}\docs"
Type: dirifempty; Name: "{app}"

[Code]
const
  MutexName = 'Local\AppLock.SingleInstance.v1';
  MachineUninstallKey =
    'Software\Microsoft\Windows\CurrentVersion\Uninstall\{7F4C1E2A-9B36-4D58-A0C7-5E1D8B2F3A64}_is1';

var
  ScopeWarningShown: Boolean;

// AppLock deliberately has no "kill me" command line: shutting it down goes through the exit
// policy so it cannot be used to bypass the lock. So the installer asks the user to close it.
function IsAppRunning(): Boolean;
begin
  Result := CheckForMutexes(MutexName);
end;

function InitializeSetup(): Boolean;
begin
  Result := True;
  if IsAppRunning() then
  begin
    MsgBox(ExpandConstant('{cm:StillRunning}'), mbError, MB_OK);
    Result := False;
  end;
end;

function InitializeUninstall(): Boolean;
begin
  Result := True;
  if IsAppRunning() then
  begin
    MsgBox(ExpandConstant('{cm:StillRunning}'), mbError, MB_OK);
    Result := False;
  end;
end;

// Install folder of an existing all-users installation, or '' when there is none.
function MachineWideInstallPath(): String;
var
  Value: String;
begin
  Result := '';
  if RegQueryStringValue(HKLM, MachineUninstallKey, 'InstallLocation', Value) then
    Result := Value
  else if RegQueryStringValue(HKLM64, MachineUninstallKey, 'InstallLocation', Value) then
    Result := Value;
end;

// Checked at the Ready page rather than at startup: by then the install scope is definitely
// settled, whereas during InitializeSetup it may not be yet. Installing per-user on top of an
// all-users installation silently leaves two copies of AppLock on the machine, each with its own
// uninstaller and its own Run key - a trap worth one dialog.
procedure CurPageChanged(CurPageID: Integer);
var
  Existing: String;
begin
  if (CurPageID <> wpReady) or ScopeWarningShown or IsAdminInstallMode then
    Exit;

  Existing := MachineWideInstallPath();
  if Existing = '' then
    Exit;

  ScopeWarningShown := True;
  if MsgBox(FmtMessage(ExpandConstant('{cm:ScopeMismatch}'), [Existing]),
            mbConfirmation, MB_YESNO or MB_DEFBUTTON2) = IDNO then
  begin
    WizardForm.Close;
  end;
end;

procedure CurUninstallStepChanged(CurUninstallStep: TUninstallStep);
var
  DataDir: String;
begin
  if CurUninstallStep <> usPostUninstall then
    Exit;

  DataDir := ExpandConstant('{localappdata}\AppLock');
  if not DirExists(DataDir) then
    Exit;

  // Never delete the PIN and the protected-app list without asking: a reinstall is common, and
  // losing the configuration silently would be a nasty surprise.
  if MsgBox(ExpandConstant('{cm:RemoveDataPrompt}'),
            mbConfirmation, MB_YESNO or MB_DEFBUTTON2) = IDYES then
  begin
    DelTree(DataDir, True, True, True);
  end;
end;
