; Padvane installer (Inno Setup 6.7 or later).
; Build: tools\build-release.ps1, which publishes the app to publish\Padvane and passes the version in.
;   iscc /DAppVersion=1.0.0-beta installer\Padvane.iss
; Artwork comes from tools\make_art.py.

#ifndef AppVersion
  #define AppVersion "0.0.0-dev"
#endif
#define AppName "Padvane"
#define AppExe "Padvane.exe"
#define AppPublisher "Ghaith Heni"
#define AppUrl "https://github.com/ghaithheni/padvane"
#define AppId "D9B5AED5-5DF1-454B-9A37-D4A632D2D118"
; "1.0.0-beta" is shown as "1.0.0 Beta"
#define ShownVersion StringChange(AppVersion, "-beta", " Beta")

[Setup]
; never change AppId: Windows uses it to recognise an existing install when updating
AppId={{{#AppId}}
AppName={#AppName}
AppVersion={#AppVersion}
AppVerName={#AppName} {#ShownVersion}
AppPublisher={#AppPublisher}
AppPublisherURL={#AppUrl}
AppSupportURL={#AppUrl}/issues
AppUpdatesURL={#AppUrl}/releases
VersionInfoVersion={#Copy(AppVersion, 1, Pos("-", AppVersion + "-") - 1)}
; Program Files: only administrators can change the files there, which is what makes the optional
; admin mode safe (it starts this exe with admin rights at sign-in)
PrivilegesRequired=admin
DefaultDirName={autopf}\{#AppName}
DisableDirPage=yes
DisableProgramGroupPage=yes
DisableReadyPage=yes
DisableWelcomePage=no
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
MinVersion=10.0.17763
UninstallDisplayIcon={app}\{#AppExe}
UninstallDisplayName={#AppName}
SetupIconFile=..\src\Padvane.App\Assets\app.ico
OutputDir=..\dist
OutputBaseFilename=Padvane-{#AppVersion}-setup
Compression=lzma2/ultra64
SolidCompression=yes
CloseApplications=no
RestartApplications=no

; Windows 11 look that follows the system's light or dark mode, in Padvane's own colours
WizardStyle=modern dynamic windows11 hidebevels
WizardBackColor=#f3f5f8
WizardBackColorDynamicDark=#191c23
WizardImageFile=art\side-100.bmp,art\side-150.bmp,art\side-200.bmp
WizardSmallImageFile=art\corner-100.png,art\corner-150.png,art\corner-200.png

[Languages]
Name: "en"; MessagesFile: "compiler:Default.isl"

[Messages]
SetupWindowTitle=Install Padvane
UninstallAppFullTitle=Uninstall Padvane
WelcomeLabel1=Install Padvane
WelcomeLabel2=Use your game controller as a mouse and keyboard: browse, watch and type from the couch.%n%nIt takes about a minute. Nothing else needs to be installed.
SelectTasksLabel2=
WizardSelectTasks=Before you install
SelectTasksDesc=Choose the extras you'd like.
WizardInstalling=Installing
InstallingLabel=This takes a few seconds.
FinishedHeadingLabel=Padvane is ready
FinishedLabelNoIcons=Plug in your controller or pair it over Bluetooth: Padvane finds it on its own and shows a short tour the first time.
FinishedLabel=Plug in your controller or pair it over Bluetooth: Padvane finds it on its own and shows a short tour the first time.%n%nYou'll find Padvane in the Start menu, and in the system tray while it runs.
ClickFinish=
ButtonFinish=&Done
ButtonInstall=&Install
ConfirmUninstall=Remove Padvane from this PC?
UninstalledAll=Padvane was removed from your computer.

[Tasks]
Name: "desktopicon"; Description: "Add a shortcut to the desktop"; Flags: unchecked

[Files]
Source: "..\publish\Padvane\*"; DestDir: "{app}"; Flags: ignoreversion recursesubdirs createallsubdirs
Source: "..\LICENSE"; DestDir: "{app}"; DestName: "LICENSE.txt"; Flags: ignoreversion

[Icons]
Name: "{autoprograms}\{#AppName}"; Filename: "{app}\{#AppExe}"
Name: "{autodesktop}\{#AppName}"; Filename: "{app}\{#AppExe}"; Tasks: desktopicon

[Run]
; runasoriginaluser: start the app with the user's normal rights, not the installer's admin rights
Filename: "{app}\{#AppExe}"; Description: "Start Padvane now"; Flags: nowait postinstall skipifsilent runasoriginaluser

[UninstallRun]
; the admin-mode task, if the user turned admin mode on
Filename: "{sys}\schtasks.exe"; Parameters: "/Delete /TN ""Padvane"" /F"; Flags: runhidden; RunOnceId: "RemoveAdminTask"

[Registry]
; the start-with-Windows entry the app writes for the user who installed it
Root: HKCU; Subkey: "Software\Microsoft\Windows\CurrentVersion\Run"; ValueType: none; ValueName: "Padvane"; Flags: uninsdeletevalue dontcreatekey

[Code]
const
  UninstallKey = 'Software\Microsoft\Windows\CurrentVersion\Uninstall\{{#AppId}}_is1';

var
  Installed: String;   // the version already installed, or '' if none
  Upgrading: Boolean;  // an older version is installed: skip the extras page, keep its choices

// ---- versions: "1.2.3" or "1.2.3-beta"; a final release ranks above its own pre-releases
function NextNumber(var S: String): Integer;
var
  I: Integer;
begin
  I := 1;
  while (I <= Length(S)) and (S[I] >= '0') and (S[I] <= '9') do
    I := I + 1;
  Result := StrToIntDef(Copy(S, 1, I - 1), 0);
  Delete(S, 1, I);   // the number and the separator after it
end;

function VersionRank(V: String): Int64;
var
  Pre: String;
  Stage: Integer;
begin
  Pre := '';
  if Pos('-', V) > 0 then
  begin
    Pre := Lowercase(Copy(V, Pos('-', V) + 1, 50));
    V := Copy(V, 1, Pos('-', V) - 1);
  end;
  if Pre = '' then Stage := 999
  else if Pos('rc', Pre) = 1 then Stage := 800
  else if Pos('beta', Pre) = 1 then Stage := 500
  else if Pos('alpha', Pre) = 1 then Stage := 100
  else Stage := 0;
  Result := NextNumber(V);
  Result := Result * 100000 + NextNumber(V);
  Result := Result * 100000 + NextNumber(V);
  Result := Result * 1000 + Stage;
end;

function Shown(V: String): String;
begin
  StringChangeEx(V, '-beta', ' Beta', True);
  Result := V;
end;

// ---- an existing install: update, reinstall or go back to an older version
function InitializeSetup(): Boolean;
var
  Choice: Integer;
begin
  Result := True;
  if not RegQueryStringValue(HKLM, UninstallKey, 'DisplayVersion', Installed) then
    Installed := '';
  Upgrading := (Installed <> '') and (VersionRank(Installed) < VersionRank('{#AppVersion}'));
  if (Installed = '') or Upgrading or WizardSilent() then
    exit;

  if VersionRank(Installed) = VersionRank('{#AppVersion}') then
    Choice := TaskDialogMsgBox('Padvane {#ShownVersion} is already installed',
      'Reinstalling puts back any missing or damaged files. Your settings and profiles are kept.',
      mbInformation, MB_OKCANCEL, ['Reinstall', 'Cancel'], 0)
  else
    Choice := TaskDialogMsgBox('A newer Padvane is installed',
      'This PC has Padvane ' + Shown(Installed) + '. Continuing replaces it with the older {#ShownVersion}. Your settings are kept, but options added in the newer version may be reset.',
      mbError, MB_OKCANCEL, ['Install the older version', 'Keep ' + Shown(Installed)], 0);
  Result := Choice = IDOK;
end;

procedure InitializeWizard();
begin
  if Installed = '' then
    exit;
  if Upgrading then
  begin
    WizardForm.Caption := 'Update Padvane';
    WizardForm.WelcomeLabel1.Caption := 'Update Padvane';
    WizardForm.WelcomeLabel2.Caption := 'Padvane ' + Shown(Installed) + ' will be updated to {#ShownVersion}.' #13#10 #13#10 +
      'Your settings, profiles and shortcuts are kept. If Padvane is running, it closes for a moment.';
  end
  else
  begin
    WizardForm.Caption := 'Reinstall Padvane';
    WizardForm.WelcomeLabel1.Caption := 'Reinstall Padvane';
    WizardForm.WelcomeLabel2.Caption := 'Padvane {#ShownVersion} will be installed again. Your settings and profiles are kept.';
  end;
end;

function ShouldSkipPage(PageID: Integer): Boolean;
begin
  // updating or reinstalling keeps the extras chosen last time
  Result := (Installed <> '') and (PageID = wpSelectTasks);
end;

procedure CurPageChanged(CurPageID: Integer);
begin
  // with an existing install, the welcome page is the last one before installing
  if (CurPageID = wpWelcome) and Upgrading then
    WizardForm.NextButton.Caption := '&Update'
  else if (CurPageID = wpWelcome) and (Installed <> '') then
    WizardForm.NextButton.Caption := '&Reinstall';
  if CurPageID = wpFinished then
    if Upgrading then
      WizardForm.FinishedHeadingLabel.Caption := 'Padvane is up to date'
    else if Installed <> '' then
      WizardForm.FinishedHeadingLabel.Caption := 'Padvane is reinstalled';
end;

// ---- before installing and uninstalling
procedure StopPadvane();
var
  Code: Integer;
begin
  // the app has no unsaved work: settings are written as they change
  Exec(ExpandConstant('{sys}\taskkill.exe'), '/IM {#AppExe} /F', '', SW_HIDE, ewWaitUntilTerminated, Code);
  Sleep(500);
end;

// The admin-mode task starts one exact exe with admin rights at sign-in. If it starts a copy other than
// the one being installed (an old folder, a development build), delete it: the user turns admin mode on
// again from the installed copy.
procedure RemoveForeignAdminTask();
var
  Output: TExecOutput;
  Code: Integer;
  Xml: String;
begin
  if not ExecAndCaptureOutput(ExpandConstant('{sys}\schtasks.exe'), '/Query /TN "Padvane" /XML', '', SW_HIDE, ewWaitUntilTerminated, Code, Output) or (Code <> 0) then
    exit;
  Xml := Lowercase(StringJoin('', Output.StdOut));
  if Pos(Lowercase('<Command>' + ExpandConstant('{app}\{#AppExe}') + '</Command>'), Xml) = 0 then
    Exec(ExpandConstant('{sys}\schtasks.exe'), '/Delete /TN "Padvane" /F', '', SW_HIDE, ewWaitUntilTerminated, Code);
end;

function PrepareToInstall(var NeedsRestart: Boolean): String;
begin
  StopPadvane();
  RemoveForeignAdminTask();
  Result := '';
end;

function InitializeUninstall(): Boolean;
begin
  StopPadvane();
  Result := True;
end;

procedure CurUninstallStepChanged(CurUninstallStep: TUninstallStep);
var
  Data: String;
begin
  if CurUninstallStep = usPostUninstall then
  begin
    Data := ExpandConstant('{localappdata}\Padvane');
    if DirExists(Data) and not UninstallSilent() then
      if TaskDialogMsgBox('Also delete your settings?',
           'Your Padvane settings, profiles and log are still on this PC. Keep them if you plan to install Padvane again.',
           mbConfirmation, MB_YESNO, ['Delete my settings', 'Keep them'], 0) = IDYES then
        DelTree(Data, True, True, True);
  end;
end;
