; avgstef installer (Inno Setup 6). Build with scripts\publish.ps1 -Installer, which publishes first.
; Installs for all users in Program Files, where no other program can change avgstef. Only then may Windows start it with
; administrator rights, which fans, power and clocks need after a restart. "Install for me only" is still possible.

#ifndef AppVersion
  #define AppVersion "2.2.0"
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
PrivilegesRequired=admin
PrivilegesRequiredOverridesAllowed=dialog commandline
; Versions before 2.2 were installed per user. Setup asks again instead of silently repeating that.
UsePreviousPrivilegesRequired=no
UsedUserAreasWarning=no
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

[UninstallRun]
; Removes the start with Windows that needs administrator rights, for every user.
Filename: "{app}\avgstef.exe"; Parameters: "--autostart-task off"; Flags: runhidden; RunOnceId: "StartTask"; Check: IsAdminInstallMode

[Code]
const
  UninstallKey = 'Software\Microsoft\Windows\CurrentVersion\Uninstall\{6E5C1F0B-6A0B-4C4B-9C0E-5A7F3B2D1E90}_is1';

// An avgstef that was installed only for this user is replaced by the one for all users. Settings and backups stay.
procedure RemovePerUserInstallation;
var
  Folder: String;
begin
  if not RegQueryStringValue(HKCU, UninstallKey, 'InstallLocation', Folder) then
    exit;

  Folder := RemoveBackslashUnlessRoot(Folder);
  if CompareText(Folder, RemoveBackslashUnlessRoot(ExpandConstant('{app}'))) = 0 then
    exit;

  DeleteFile(Folder + '\avgstef.exe');
  DeleteFile(Folder + '\LICENSE');
  DeleteFile(Folder + '\unins000.exe');
  DeleteFile(Folder + '\unins000.dat');
  RemoveDir(Folder);
  DeleteFile(ExpandConstant('{userprograms}\avgstef\avgstef.lnk'));
  RemoveDir(ExpandConstant('{userprograms}\avgstef'));
  DeleteFile(ExpandConstant('{userdesktop}\avgstef.lnk'));
  RegDeleteKeyIncludingSubkeys(HKCU, UninstallKey);
end;

procedure CurStepChanged(CurStep: TSetupStep);
begin
  if (CurStep = ssPostInstall) and IsAdminInstallMode then
    RemovePerUserInstallation;
end;

// Settings, logs, backups and profiles live in %LOCALAPPDATA%\avgstef and %APPDATA%\avgstef.
// They are kept on uninstall unless the user explicitly asks to remove them.
procedure CurUninstallStepChanged(CurUninstallStep: TUninstallStep);
begin
  if CurUninstallStep = usPostUninstall then
  begin
    if UninstallSilent then
      exit;

    if MsgBox('Also remove your avgstef settings, logs, backups and profiles?' + #13#10 +
              'Choose No to keep them (for example if you reinstall later).',
              mbConfirmation, MB_YESNO or MB_DEFBUTTON2) = IDYES then
    begin
      DelTree(ExpandConstant('{localappdata}\avgstef'), True, True, True);
      DelTree(ExpandConstant('{userappdata}\avgstef'), True, True, True);
    end;
  end;
end;
