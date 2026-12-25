; avgstef installer (Inno Setup 6). Build with scripts\publish.ps1 -Installer, which publishes first.
; Installs for all users in Program Files, where no other program can change avgstef. Only then may Windows start it with
; administrator rights, which fans, power and clocks need after a restart. "Install for me only" is still possible.

#ifndef AppVersion
  #define AppVersion "2.3.0"
#endif

[Setup]
AppId={{6E5C1F0B-6A0B-4C4B-9C0E-5A7F3B2D1E90}
AppName=avgstef
AppVersion={#AppVersion}
AppPublisher=avgstef contributors
; Windows on ARM refuses to start every setup whose company and product both begin with "avg", because it takes them for AVG
; Antivirus. So the file properties of the setup name the product the other way round. Everything people see stays avgstef.
VersionInfoProductName=Control Center by avgstef
VersionInfoVersion={#AppVersion}
VersionInfoProductTextVersion={#AppVersion}
; Shown before anything is installed: which places avgstef contacts, and that there is a switch for each.
InfoBeforeFile=privacy.txt
#ifdef SignedUninstallerDir
; The uninstaller has to be signed before it is packed. The first run leaves it in this folder and stops, the second uses it.
SignedUninstaller=yes
SignedUninstallerDir={#SignedUninstallerDir}
#endif
AppComments=Windows optimization, software management, maintenance and personalization.
DefaultDirName={autopf}\avgstef
DefaultGroupName=avgstef
DisableProgramGroupPage=yes
PrivilegesRequired=admin
PrivilegesRequiredOverridesAllowed=dialog commandline
; Versions before 2.2 were installed per user. Setup asks again instead of silently repeating that.
UsePreviousPrivileges=no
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
; Only for the first installation. Afterwards Settings > What leaves this PC has the same switches.
Name: "onlinepictures"; Description: "Load covers, trailers and app icons from the internet"; GroupDescription: "avgstef may use the internet to:"; Check: IsFirstTime
Name: "onlineversion"; Description: "Look once a day for a new version of avgstef"; GroupDescription: "avgstef may use the internet to:"; Check: IsFirstTime
Name: "onlineupdates"; Description: "Look once a day for updates of your apps"; GroupDescription: "avgstef may use the internet to:"; Check: IsFirstTime

[InstallDelete]
; Libraries that an older version needed must not stay beside the new one.
Type: files; Name: "{app}\*.dll"

[Files]
Source: "..\artifacts\publish\win-x64\avgstef.exe"; DestDir: "{app}"; Flags: ignoreversion
; The libraries must lie here and not in a temporary folder, where other programs could swap them.
Source: "..\artifacts\publish\win-x64\*.dll"; DestDir: "{app}"; Flags: ignoreversion
Source: "..\LICENSE"; DestDir: "{app}"; Flags: ignoreversion

[Icons]
Name: "{group}\avgstef"; Filename: "{app}\avgstef.exe"; AppUserModelID: "avgstef.ControlCenter"
Name: "{autodesktop}\avgstef"; Filename: "{app}\avgstef.exe"; AppUserModelID: "avgstef.ControlCenter"; Tasks: desktopicon

[Registry]
; The start with Windows, which avgstef makes itself for the signed-in user.
Root: HKCU; Subkey: "Software\Microsoft\Windows\CurrentVersion\Run"; ValueType: none; ValueName: "avgstef"; Flags: uninsdeletevalue dontcreatekey

; What avgstef may look up on the internet, for the first settings of every user.
Root: HKA; Subkey: "Software\avgstef"; Flags: uninsdeletekey
Root: HKA; Subkey: "Software\avgstef"; ValueType: dword; ValueName: "OnlinePictures"; ValueData: "1"; Check: IsFirstTime; Tasks: onlinepictures
Root: HKA; Subkey: "Software\avgstef"; ValueType: dword; ValueName: "OnlinePictures"; ValueData: "0"; Check: IsFirstTime; Tasks: not onlinepictures
Root: HKA; Subkey: "Software\avgstef"; ValueType: dword; ValueName: "CheckNewVersion"; ValueData: "1"; Check: IsFirstTime; Tasks: onlineversion
Root: HKA; Subkey: "Software\avgstef"; ValueType: dword; ValueName: "CheckNewVersion"; ValueData: "0"; Check: IsFirstTime; Tasks: not onlineversion
Root: HKA; Subkey: "Software\avgstef"; ValueType: dword; ValueName: "CheckAppUpdates"; ValueData: "1"; Check: IsFirstTime; Tasks: onlineupdates
Root: HKA; Subkey: "Software\avgstef"; ValueType: dword; ValueName: "CheckAppUpdates"; ValueData: "0"; Check: IsFirstTime; Tasks: not onlineupdates

[Run]
Filename: "{app}\avgstef.exe"; Description: "Start avgstef"; Flags: nowait postinstall skipifsilent

[UninstallRun]
; Removes the start with Windows that needs administrator rights, for every user.
Filename: "{app}\avgstef.exe"; Parameters: "--autostart-task off"; Flags: runhidden; RunOnceId: "StartTask"; Check: IsAdminInstallMode

[Code]
const
  UninstallKey = 'Software\Microsoft\Windows\CurrentVersion\Uninstall\{6E5C1F0B-6A0B-4C4B-9C0E-5A7F3B2D1E90}_is1';

// Somebody who already uses avgstef has chosen in Settings.
function IsFirstTime: Boolean;
begin
  Result := not FileExists(ExpandConstant('{localappdata}\avgstef\settings.json'));
end;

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
  DelTree(Folder + '\*.dll', False, True, False);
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

var
  // True while Windows still has changes from avgstef. Only avgstef.db knows the values from before.
  KeepOriginals: Boolean;

function UndoEverything(Parameters: String): Integer;
begin
  if not Exec(ExpandConstant('{app}\avgstef.exe'), '--undo-everything' + Parameters, '', SW_HIDE, ewWaitUntilTerminated, Result) then
    Result := 2;
end;

// Asks before the program is removed, because afterwards nothing can undo the tweaks any more.
procedure AskToPutBack;
begin
  KeepOriginals := UndoEverything(' check') <> 0;
  if UninstallSilent or not KeepOriginals then
    exit;

  if MsgBox('Put Windows back the way it was before avgstef changed it?' + #13#10 + #13#10 +
            'Yes takes back every tweak that is still active. This can take a minute.' + #13#10 +
            'No leaves the tweaks on. The saved original values are kept either way until everything is undone.',
            mbConfirmation, MB_YESNO) <> IDYES then
    exit;

  KeepOriginals := UndoEverything('') <> 0;
  if KeepOriginals then
    MsgBox('Some changes could not be taken back. Their original values stay saved, so you can install avgstef again and undo them there.', mbInformation, MB_OK)
  else
    MsgBox('Every tweak was taken back. Some of them end fully after the next restart.', mbInformation, MB_OK);
end;

// Removes everything in a folder except the saved original values.
procedure DeleteAllButOriginals(Folder: String);
var
  Found: TFindRec;
begin
  if FindFirst(Folder + '\*', Found) then
  try
    repeat
      if (Found.Name <> '.') and (Found.Name <> '..') and (Pos('avgstef.db', Lowercase(Found.Name)) <> 1) then
        DelTree(Folder + '\' + Found.Name, True, True, True);
    until not FindNext(Found);
  finally
    FindClose(Found);
  end;
end;

// Settings, logs, backups and profiles live in %LOCALAPPDATA%\avgstef and %APPDATA%\avgstef.
// They are kept on uninstall unless the user explicitly asks to remove them.
procedure CurUninstallStepChanged(CurUninstallStep: TUninstallStep);
begin
  if CurUninstallStep = usUninstall then
    AskToPutBack;

  if CurUninstallStep = usPostUninstall then
  begin
    if UninstallSilent then
      exit;

    if MsgBox('Also remove your avgstef settings, logs, backups and profiles?' + #13#10 +
              'Choose No to keep them (for example if you reinstall later).',
              mbConfirmation, MB_YESNO or MB_DEFBUTTON2) = IDYES then
    begin
      DelTree(ExpandConstant('{localappdata}\avgstef'), True, True, True);
      if KeepOriginals then
        DeleteAllButOriginals(ExpandConstant('{userappdata}\avgstef'))
      else
        DelTree(ExpandConstant('{userappdata}\avgstef'), True, True, True);
    end;
  end;
end;
