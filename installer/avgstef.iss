; avgstef installer (Inno Setup 6). Build with scripts\publish.ps1 -Installer, which publishes first.
; Installs per user by default (no administrator prompt); choose "Install for all users" to install to Program Files.

#ifndef AppVersion
  #define AppVersion "2.0.0"
#endif

[Setup]
AppId={{6E5C1F0B-6A0B-4C4B-9C0E-5A7F3B2D1E90}
AppName=avgstef
AppVersion={#AppVersion}
AppPublisher=avgstef contributors
AppComments=Windows optimization, software management, maintenance and personalization.
DefaultDirName={autopf}\avgstef
DefaultGroupName=avgstef
DisableProgramGroupPage=yes
PrivilegesRequired=lowest
PrivilegesRequiredOverridesAllowed=dialog
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
MinVersion=10.0.19041
OutputDir=..\artifacts\installer
OutputBaseFilename=avgstef-setup-{#AppVersion}
SetupIconFile=..\assets\avgstef.ico
UninstallDisplayIcon={app}\avgstef.exe
Compression=lzma2/max
SolidCompression=yes
WizardStyle=modern
CloseApplications=yes
RestartApplications=no

[Languages]
Name: "english"; MessagesFile: "compiler:Default.isl"

[Tasks]
Name: "desktopicon"; Description: "Create a desktop shortcut"; GroupDescription: "Shortcuts:"; Flags: unchecked

[Files]
Source: "..\artifacts\publish\win-x64\avgstef.exe"; DestDir: "{app}"; Flags: ignoreversion
Source: "..\LICENSE"; DestDir: "{app}"; Flags: ignoreversion

[Icons]
Name: "{group}\avgstef"; Filename: "{app}\avgstef.exe"; AppUserModelID: "avgstef.ControlCenter"
Name: "{autodesktop}\avgstef"; Filename: "{app}\avgstef.exe"; AppUserModelID: "avgstef.ControlCenter"; Tasks: desktopicon

[Run]
Filename: "{app}\avgstef.exe"; Description: "Start avgstef"; Flags: nowait postinstall skipifsilent

[Code]
// Settings, logs, backups and profiles live in %LOCALAPPDATA%\avgstef and %APPDATA%\avgstef.
// They are kept on uninstall unless the user explicitly asks to remove them.
procedure CurUninstallStepChanged(CurUninstallStep: TUninstallStep);
begin
  if CurUninstallStep = usPostUninstall then
  begin
    if MsgBox('Also remove your avgstef settings, logs, backups and profiles?' + #13#10 +
              'Choose No to keep them (for example if you reinstall later).',
              mbConfirmation, MB_YESNO or MB_DEFBUTTON2) = IDYES then
    begin
      DelTree(ExpandConstant('{localappdata}\avgstef'), True, True, True);
      DelTree(ExpandConstant('{userappdata}\avgstef'), True, True, True);
    end;
  end;
end;
