; Installateur Windows de SecureNote Portable (Inno Setup 6).
; Fabrication : pwsh build/make-installer.ps1   (version lue dans Directory.Build.props)
;
; Principes :
;  - installation pour l'utilisateur courant, SANS droits administrateur, dans %LOCALAPPDATA%\Programs par defaut
;    (le dossier Data doit rester inscriptible : pas de Program Files) ;
;  - seuls le programme, ses bibliotheques et le README sont installes. Les coffres, sauvegardes et reglages
;    (Data\Vaults, Backups, Config, Logs, Temp) ne sont JAMAIS copies depuis le poste de fabrication ni supprimes
;    a la desinstallation ;
;  - aucun acces reseau, aucune telemetrie.

#ifndef AppVersion
  #define AppVersion "0.0.0"
#endif
#define AppName "SecureNote Portable"
#define AppExe "SecureNotePortable.exe"
#define Dist "..\dist\SecureNotePortable"

[Setup]
AppId={{6B0D5E0C-3E3B-4C2A-9D5B-5E7B2F6A1C41}
AppName={#AppName}
AppVersion={#AppVersion}
AppVerName={#AppName} {#AppVersion}
AppPublisher=SecureNote Portable
DefaultDirName={localappdata}\Programs\{#AppName}
DefaultGroupName={#AppName}
DisableProgramGroupPage=yes
PrivilegesRequired=lowest
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
LicenseFile=..\LICENSE
SetupIconFile=..\src\SecureNote.App\Assets\app.ico
UninstallDisplayIcon={app}\{#AppExe}
OutputDir=..\dist\Installer
OutputBaseFilename=SecureNotePortable-Setup-{#AppVersion}
Compression=lzma2/ultra64
SolidCompression=yes
WizardStyle=modern
CloseApplications=yes
RestartApplications=no
UsePreviousAppDir=yes
VersionInfoVersion={#AppVersion}
VersionInfoDescription={#AppName} - installation

[Languages]
Name: "french"; MessagesFile: "compiler:Languages\French.isl"

[Tasks]
Name: "desktopicon"; Description: "Créer un raccourci sur le Bureau"; GroupDescription: "Raccourcis :"; Flags: unchecked

[Dirs]
; Dossiers de donnees : crees vides, conserves a la desinstallation.
Name: "{app}\Data\Vaults"; Flags: uninsneveruninstall
Name: "{app}\Data\Backups"; Flags: uninsneveruninstall
Name: "{app}\Data\Config"; Flags: uninsneveruninstall
Name: "{app}\Data\Logs"; Flags: uninsneveruninstall
Name: "{app}\Data\Temp"; Flags: uninsneveruninstall

[Files]
Source: "{#Dist}\{#AppExe}"; DestDir: "{app}"; Flags: ignoreversion
Source: "{#Dist}\Data\lib\*"; DestDir: "{app}\Data\lib"; Flags: ignoreversion recursesubdirs
Source: "{#Dist}\Data\README.txt"; DestDir: "{app}\Data"; Flags: ignoreversion

[Icons]
Name: "{group}\{#AppName}"; Filename: "{app}\{#AppExe}"
Name: "{group}\Désinstaller {#AppName}"; Filename: "{uninstallexe}"
Name: "{autodesktop}\{#AppName}"; Filename: "{app}\{#AppExe}"; Tasks: desktopicon

[Run]
Filename: "{app}\{#AppExe}"; Description: "Lancer {#AppName}"; Flags: nowait postinstall skipifsilent

[Code]
// A la desinstallation, rappeler que les coffres sont conserves (ils ne sont pas supprimes par ce programme).
procedure CurUninstallStepChanged(CurUninstallStep: TUninstallStep);
begin
  if (CurUninstallStep = usPostUninstall) and DirExists(ExpandConstant('{app}\Data\Vaults')) then
    if not UninstallSilent then
      MsgBox('Vos coffres, sauvegardes et réglages ont été conservés dans :' + #13#10 +
             ExpandConstant('{app}\Data') + #13#10#13#10 +
             'Supprimez ce dossier vous-même seulement si vous n''en avez plus besoin.',
             mbInformation, MB_OK);
end;
