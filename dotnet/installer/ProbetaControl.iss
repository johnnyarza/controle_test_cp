; Probeta Control installer (Inno Setup 7). Build it with build-installer.ps1, which compiles the program in
; Release, runs its self-test, fetches the .NET Framework 4.8 offline installer and calls ISCC with the paths below.
;
; - Installs ProbetaControl.exe (one file) in Program Files, for every Windows user of the PC (needs an administrator).
; - Creates C:\ProgramData\ProbetaControl, writable by the PC's users: the connection file (ProbetaControl.config,
;   encrypted for the PC) is saved there, because Program Files is read-only for them.
; - Installs .NET Framework 4.8 first when the PC lacks it (bundled offline installer, no internet needed).
; - Installing again with a newer setup updates the program in place (same AppId) and keeps the connection.
; - Uninstalling leaves C:\ProgramData\ProbetaControl, so a reinstall finds its connection again.

#define AppName "Probeta Control"
#define AppExe "ProbetaControl.exe"

#ifndef SourceExe
  #define SourceExe "..\src\ProbetaControl\bin\Release\net48\ProbetaControl.exe"
#endif
#ifndef DotNetInstaller
  #define DotNetInstaller "redist\ndp48-x86-x64-allos-enu.exe"
#endif
#define DotNetInstallerName ExtractFileName(DotNetInstaller)
#define AppVersion GetVersionNumbersString(SourceExe)

[Setup]
; Never change AppId: it is how a newer setup finds and updates an installed copy.
AppId={{C441F6FD-AFBB-436F-B0DE-68FF1D207710}
AppName={#AppName}
AppVersion={#AppVersion}
AppVerName={#AppName} {#AppVersion}
VersionInfoVersion={#AppVersion}
VersionInfoDescription=Instalador de {#AppName}
DefaultDirName={autopf}\{#AppName}
; The exe is "any CPU": on 64-bit Windows it runs as 64-bit, so it goes to Program Files, not Program Files (x86).
ArchitecturesInstallIn64BitMode=x64compatible
DisableProgramGroupPage=yes
PrivilegesRequired=admin
; .NET Framework 4.8 needs Windows 7 SP1 or later.
MinVersion=6.1sp1
OutputDir=output
OutputBaseFilename=ProbetaControl-Setup-{#AppVersion}
SetupIconFile=..\src\ProbetaControl\Assets\app.ico
UninstallDisplayIcon={app}\{#AppExe}
UninstallDisplayName={#AppName}
Compression=lzma2/max
SolidCompression=yes
WizardStyle=modern
; A running copy is closed (and the user warned) before its exe is replaced.
CloseApplications=yes
RestartApplications=no

[Languages]
Name: "es"; MessagesFile: "compiler:Languages\Spanish.isl"

[Tasks]
Name: "desktopicon"; Description: "{cm:CreateDesktopIcon}"; GroupDescription: "{cm:AdditionalIcons}"

[Dirs]
Name: "{commonappdata}\ProbetaControl"; Permissions: users-modify; Flags: uninsneveruninstall

[Files]
Source: "{#SourceExe}"; DestDir: "{app}"; Flags: ignoreversion
; Extracted and run by PrepareToInstall only when .NET 4.8 is missing.
Source: "{#DotNetInstaller}"; Flags: dontcopy

[Icons]
Name: "{autoprograms}\{#AppName}"; Filename: "{app}\{#AppExe}"
Name: "{autodesktop}\{#AppName}"; Filename: "{app}\{#AppExe}"; Tasks: desktopicon

[Run]
Filename: "{app}\{#AppExe}"; Description: "{cm:LaunchProgram,{#AppName}}"; Flags: nowait postinstall skipifsilent; Check: not DotNetNeedsRestart

[Code]
const
  // "Release" value of .NET Framework 4.8 (any Windows); 4.8.1 and later are higher.
  DotNet48Release = 528040;

var
  DotNetRestart: Boolean;

function IsDotNet48Installed: Boolean;
var
  Release: Cardinal;
begin
  Result := RegQueryDWordValue(HKLM, 'SOFTWARE\Microsoft\NET Framework Setup\NDP\v4\Full', 'Release', Release)
    and (Release >= DotNet48Release);
end;

function DotNetNeedsRestart: Boolean;
begin
  Result := DotNetRestart;
end;

// Runs before any file is copied: installs .NET 4.8 if needed, showing Microsoft's own progress window.
function PrepareToInstall(var NeedsRestart: Boolean): String;
var
  ResultCode: Integer;
begin
  Result := '';
  if IsDotNet48Installed then
    Exit;

  WizardForm.PreparingLabel.Caption := 'Instalando .NET Framework 4.8 (puede tardar varios minutos)…';
  WizardForm.PreparingLabel.Visible := True;
  ExtractTemporaryFile('{#DotNetInstallerName}');
  if not Exec(ExpandConstant('{tmp}\{#DotNetInstallerName}'), '/passive /norestart', '', SW_SHOW, ewWaitUntilTerminated, ResultCode) then
    Result := 'No se pudo iniciar el instalador de .NET Framework 4.8: ' + SysErrorMessage(ResultCode)
  else if (ResultCode = 3010) or (ResultCode = 1641) then
    DotNetRestart := True
  else if ResultCode = 1602 then
    Result := 'Se canceló la instalación de .NET Framework 4.8. Probeta Control la necesita para funcionar.'
  else if ResultCode <> 0 then
    Result := Format('La instalación de .NET Framework 4.8 terminó con el código %d. Instálelo a mano (ndp48-x86-x64-allos-enu.exe) ' +
      'y vuelva a ejecutar este instalador.', [ResultCode]);
  WizardForm.PreparingLabel.Visible := False;
end;

// .NET 4.8 asked for a restart: Setup offers it on its last page (the program starts after the restart).
function NeedRestart: Boolean;
begin
  Result := DotNetRestart;
end;
