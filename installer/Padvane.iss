; Padvane installer (Inno Setup 6).
; Build: tools\build-release.ps1, which publishes the app to publish\Padvane and passes the version in.
;   iscc /DAppVersion=1.0.0-beta installer\Padvane.iss

#ifndef AppVersion
  #define AppVersion "0.0.0-dev"
#endif
#define AppName "Padvane"
#define AppExe "Padvane.exe"
#define AppPublisher "Ghaith Heni"
#define AppUrl "https://github.com/ghaithheni/padvane"

[Setup]
; never change AppId: Windows uses it to recognise an existing install when updating
AppId={{D9B5AED5-5DF1-454B-9A37-D4A632D2D118}
AppName={#AppName}
AppVersion={#AppVersion}
AppVerName={#AppName} {#AppVersion}
AppPublisher={#AppPublisher}
AppPublisherURL={#AppUrl}
AppSupportURL={#AppUrl}/issues
AppUpdatesURL={#AppUrl}/releases
VersionInfoVersion={#Copy(AppVersion, 1, Pos("-", AppVersion + "-") - 1)}
; Program Files: only administrators can change the files there, which is what makes the optional
; admin mode safe (it starts this exe with admin rights at sign-in)
PrivilegesRequired=admin
DefaultDirName={autopf}\{#AppName}
DisableDirPage=auto
DisableProgramGroupPage=yes
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
MinVersion=10.0.17763
UninstallDisplayIcon={app}\{#AppExe}
UninstallDisplayName={#AppName}
SetupIconFile=..\src\Padvane.App\Assets\app.ico
LicenseFile=..\LICENSE
OutputDir=..\dist
OutputBaseFilename=Padvane-{#AppVersion}-setup
Compression=lzma2/ultra64
SolidCompression=yes
WizardStyle=modern
CloseApplications=no
RestartApplications=no

[Languages]
Name: "en"; MessagesFile: "compiler:Default.isl"

[Tasks]
Name: "desktopicon"; Description: "Create a desktop shortcut"; GroupDescription: "Shortcuts:"; Flags: unchecked

[Files]
Source: "..\publish\Padvane\*"; DestDir: "{app}"; Flags: ignoreversion recursesubdirs createallsubdirs
Source: "..\LICENSE"; DestDir: "{app}"; DestName: "LICENSE.txt"; Flags: ignoreversion

[Icons]
Name: "{autoprograms}\{#AppName}"; Filename: "{app}\{#AppExe}"
Name: "{autodesktop}\{#AppName}"; Filename: "{app}\{#AppExe}"; Tasks: desktopicon

[Run]
; runasoriginaluser: start the app with the user's normal rights, not the installer's admin rights
Filename: "{app}\{#AppExe}"; Description: "Start Padvane"; Flags: nowait postinstall skipifsilent runasoriginaluser

[UninstallRun]
; the admin-mode task, if the user turned admin mode on
Filename: "{sys}\schtasks.exe"; Parameters: "/Delete /TN ""Padvane"" /F"; Flags: runhidden; RunOnceId: "RemoveAdminTask"

[Registry]
; the start-with-Windows entry the app writes for the user who installed it
Root: HKCU; Subkey: "Software\Microsoft\Windows\CurrentVersion\Run"; ValueType: none; ValueName: "Padvane"; Flags: uninsdeletevalue dontcreatekey

[Code]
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
      if MsgBox('Also delete your Padvane settings, profiles and log?' #13#10 #13#10 +
                'Keep them if you plan to install Padvane again.', mbConfirmation, MB_YESNO or MB_DEFBUTTON2) = IDYES then
        DelTree(Data, True, True, True);
  end;
end;
