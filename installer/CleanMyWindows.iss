; Clean My Windows installer (Inno Setup 6). Why Inno Setup and not WiX/MSI: docs/RELEASE.md §Installer.
;
; Built by .github/workflows/release.yml:
;   ISCC.exe /DAppVersion=0.2.0 /DArch=x64 /DSourceDir=<stage> /DOutputDir=<dist> [/DSign /Scmwsign="signtool.exe sign ... $f"] installer\CleanMyWindows.iss
; <stage> holds the published app (CleanMyWindows.exe and its runtime), CleanMyWindows.Helper.exe (single file) and catalog\.
;
; What it does (docs/HELPER.md §6):
;  * installs everything to C:\Program Files\Clean My Windows (not user-writable; the helper refuses to run otherwise);
;  * registers CleanMyWindowsHelper as LocalSystem, delayed automatic start, restart on failure, unrestricted service SID, and
;    starts it; creates %ProgramData%\Clean My Windows with SYSTEM/Administrators-only access when it doesn't exist yet;
;  * Start menu and desktop shortcuts with the app icon; the Start-menu one carries the app's AppUserModelID
;    (dynnx.CleanMyWindows, Tray/AppNotifier.cs), so Windows notifications show under Clean My Windows;
;  * upgrades in place (same AppId): stops the service and closes the app first, replaces the files, starts both again
;    (a silent upgrade not run as SYSTEM, or any silent install run with /RELAUNCH as the in-app updater does, starts the app afterwards:
;    the updater closes the app itself before setup gets there, so Restart Manager has nothing to restart;
;    /NORELAUNCH turns that off);
;  * uninstall stops and removes the service and offers "Undo all changes Clean My Windows made" plus a choice for
;    files still in the 7-day hold (CleanMyWindows.Helper.exe --undo-all --holds=restore|purge|keep).
;    Silent uninstall: unins000.exe /VERYSILENT [/UNDOALL] [/HOLDS=restore|purge|keep] (default: no undo, keep).
;    It also removes what the app made per user: the "start when I sign in" Run value and the Scheduled care task of
;    every account (RemovePerUserEntries).

#define AppName "Clean My Windows"
#define AppExe "CleanMyWindows.exe"
#define HelperExe "CleanMyWindows.Helper.exe"
#define ServiceName "CleanMyWindowsHelper"
; Keep in step with AppNotifier.Aumid in src/Spruce.App/Tray/AppNotifier.cs.
#define AppUserModelId "dynnx.CleanMyWindows"

#ifndef AppVersion
  #define AppVersion "0.0.0"
#endif
; Numeric part only (0.3.0-beta.1 -> 0.3.0) for the file version resource.
#ifndef AppVersionNumeric
  #define AppVersionNumeric AppVersion
#endif
#ifndef Arch
  #define Arch "x64"
#endif
#ifndef SourceDir
  #define SourceDir "..\publish\win-" + Arch
#endif
#ifndef OutputDir
  #define OutputDir "..\dist"
#endif

[Setup]
; Never change the AppId: it is how an upgrade finds the installed copy.
AppId={{8E0B6A51-2C4D-4E59-9A0B-6C1F3D2E7A10}
AppName={#AppName}
AppVersion={#AppVersion}
AppVerName={#AppName} {#AppVersion}
AppPublisher={#AppName}
AppPublisherURL=https://github.com/dynnx/clean-my-windows
VersionInfoVersion={#AppVersionNumeric}
VersionInfoProductName={#AppName}
VersionInfoDescription={#AppName} setup
DefaultDirName={autopf}\{#AppName}
; Fixed under Program Files: the helper only trusts clients in an admin-only folder (docs/HELPER.md §4).
DisableDirPage=yes
DefaultGroupName={#AppName}
DisableProgramGroupPage=yes
PrivilegesRequired=admin
#if Arch == "arm64"
ArchitecturesAllowed=arm64
ArchitecturesInstallIn64BitMode=arm64
#else
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
#endif
MinVersion=10.0.17763
OutputDir={#OutputDir}
OutputBaseFilename=CleanMyWindows-{#AppVersion}-{#Arch}-setup
; Icons are referenced by path: the brand work replaces these files in place.
SetupIconFile=..\src\Spruce.App\Assets\Spruce.ico
UninstallDisplayIcon={app}\{#AppExe}
UninstallDisplayName={#AppName}
Compression=lzma2/max
SolidCompression=yes
WizardStyle=modern
; Closes Clean My Windows (app and tray) before files are replaced, and starts it again afterwards.
CloseApplications=force
RestartApplications=yes
SetupLogging=yes
#ifdef Sign
SignTool=cmwsign
SignedUninstaller=yes
#endif

[Languages]
Name: "english"; MessagesFile: "compiler:Default.isl"

[Tasks]
Name: "desktopicon"; Description: "{cm:CreateDesktopIcon}"; GroupDescription: "{cm:AdditionalIcons}"

[InstallDelete]
; The helper loads every JSON under catalog\: one dropped from a release must not linger from the last one.
Type: filesandordirs; Name: "{app}\catalog"

[Files]
Source: "{#SourceDir}\*"; DestDir: "{app}"; Excludes: "*.pdb,appsettings.Development.json,Spruce.SmokeClient*"; Flags: ignoreversion recursesubdirs createallsubdirs

[Icons]
Name: "{autoprograms}\{#AppName}"; Filename: "{app}\{#AppExe}"; IconFilename: "{app}\Assets\Spruce.ico"; Comment: "Clean up and tune up this PC"; AppUserModelID: "{#AppUserModelId}"
Name: "{autodesktop}\{#AppName}"; Filename: "{app}\{#AppExe}"; IconFilename: "{app}\Assets\Spruce.ico"; Tasks: desktopicon

[Run]
; Interactive install: the "Launch Clean My Windows" box on the last page.
Filename: "{app}\{#AppExe}"; Description: "{cm:LaunchProgram,{#AppName}}"; Flags: nowait postinstall skipifsilent runasoriginaluser
; Silent upgrade (the in-app updater): start the app again, as the user who ran setup. See ShouldRelaunch.
Filename: "{app}\{#AppExe}"; Flags: nowait runasoriginaluser; Check: ShouldRelaunch

[UninstallDelete]
Type: dirifempty; Name: "{app}"

[Code]
const
  ServiceName = '{#ServiceName}';
  CRLF = #13#10;

var
  ServiceProblems: String;
  UndoAll: Boolean;
  HoldsChoice: String;
  IsUpgrade: Boolean;

{ ---------- helpers ---------- }

function HasSwitch(const Name: String): Boolean;
var
  I: Integer;
begin
  Result := False;
  for I := 1 to ParamCount do
    if CompareText(ParamStr(I), Name) = 0 then Result := True;
end;

function Sc(const Params: String): Integer;
var
  Code: Integer;
begin
  if not Exec(ExpandConstant('{sys}\sc.exe'), Params, '', SW_HIDE, ewWaitUntilTerminated, Code) then
    Code := -1;
  Log('sc.exe ' + Params + ' -> ' + IntToStr(Code));
  Result := Code;
end;

function ServiceExists(): Boolean;
begin
  { 1060 = ERROR_SERVICE_DOES_NOT_EXIST }
  Result := Sc('query ' + ServiceName) = 0;
end;

procedure Problem(const What: String; Code: Integer);
begin
  ServiceProblems := ServiceProblems + '  ' + What + ' (code ' + IntToStr(Code) + ')' + CRLF;
end;

function PowerShell(const Script: String): Integer;
var
  Code: Integer;
begin
  if not Exec(ExpandConstant('{sys}\WindowsPowerShell\v1.0\powershell.exe'),
    '-NoProfile -NonInteractive -ExecutionPolicy Bypass -Command "' + Script + '"', '', SW_HIDE, ewWaitUntilTerminated, Code) then
    Code := -1;
  Log('powershell ' + Script + ' -> ' + IntToStr(Code));
  Result := Code;
end;

{ Stops the helper and waits until its process has gone, so its exe can be replaced or removed. }
procedure StopService();
begin
  if not ServiceExists() then exit;
  PowerShell('$s = Get-Service -Name ''' + ServiceName + ''' -ErrorAction SilentlyContinue; ' +
    'if ($s -and $s.Status -ne ''Stopped'') { Stop-Service -InputObject $s -Force -ErrorAction SilentlyContinue; ' +
    'try { $s.WaitForStatus(''Stopped'', [TimeSpan]::FromSeconds(60)) } catch { } }; ' +
    'Get-Process -Name ''CleanMyWindows.Helper'' -ErrorAction SilentlyContinue | Wait-Process -Timeout 30 -ErrorAction SilentlyContinue');
end;

{ Closes Clean My Windows windows and the tray (only copies running from the install folder). }
procedure CloseApp();
begin
  PowerShell('$d = ''' + ExpandConstant('{app}') + '\''; Get-Process -Name ''CleanMyWindows'' -ErrorAction SilentlyContinue | ' +
    'Where-Object { $_.Path -and $_.Path.StartsWith($d, [StringComparison]::OrdinalIgnoreCase) } | Stop-Process -Force -ErrorAction SilentlyContinue');
end;

{ ---------- install ---------- }

{ True when this PC already has Clean My Windows (the AppId's uninstall key exists). Admin installs write it under
  HKLM in the 64-bit view; the other views are checked too in case an older setup wrote it there. }
function FindExistingInstall(): Boolean;
var
  Key: String;
begin
  Key := ExpandConstant('Software\Microsoft\Windows\CurrentVersion\Uninstall\{#SetupSetting("AppId")}_is1');
  Result := RegKeyExists(HKLM, Key) or RegKeyExists(HKCU, Key);
  if (not Result) and IsWin64 then
    Result := RegKeyExists(HKLM64, Key) or RegKeyExists(HKCU64, Key) or RegKeyExists(HKLM32, Key) or RegKeyExists(HKCU32, Key);
end;

function InitializeSetup(): Boolean;
begin
  IsUpgrade := FindExistingInstall();
  if IsUpgrade then Log('existing install found: upgrade') else Log('no existing install found');
  Result := True;
end;

{ True when setup runs as LocalSystem, as deployment tools (Intune, SCCM, PDQ) run it. The account name is checked,
  and the profile path too, since the name can be translated on some Windows languages but the path is not. }
function RunningAsSystem(): Boolean;
begin
  Result := (CompareText(GetUserNameString(), 'SYSTEM') = 0) or
    (Pos('\config\systemprofile', Lowercase(ExpandConstant('{userappdata}'))) > 0);
end;

{ [Run] Check for the silent relaunch. The in-app updater closes the app before it starts setup, so Restart Manager
  has nothing to restart; this starts it again. Updaters from 0.3.0 on pass /RELAUNCH; older ones (0.2.0) don't, so
  a silent upgrade of an existing install relaunches too, unless setup runs as SYSTEM: a fleet upgrade from a
  deployment tool would otherwise start the app in session 0 as SYSTEM, where nobody sees it. /NORELAUNCH turns it
  off (scripted installs, CI). Interactive installs use the postinstall box instead. }
function ShouldRelaunch(): Boolean;
begin
  Result := WizardSilent() and (not HasSwitch('/NORELAUNCH')) and
    (HasSwitch('/RELAUNCH') or (IsUpgrade and (not RunningAsSystem())));
  if Result then Log('starting the app again after a silent install');
end;

function PrepareToInstall(var NeedsRestart: Boolean): String;
begin
  { Upgrade: the running helper holds its exe open. Restart Manager (CloseApplications) closes the app itself. }
  StopService();
  Result := '';
end;

{ %ProgramData%\Clean My Windows: SYSTEM and Administrators only, made before the service first starts so there is no window in
  which a user could create it. An existing folder is left alone: the helper checks its owner at every start and moves
  aside one it didn't make (docs/HELPER.md §4). }
procedure SecureDataFolder();
var
  Dir: String;
  Code: Integer;
begin
  Dir := ExpandConstant('{commonappdata}\Clean My Windows');
  if DirExists(Dir) then
  begin
    Log(Dir + ' exists; the helper re-checks it at start');
    exit;
  end;
  if not CreateDir(Dir) then
  begin
    Log('could not create ' + Dir + ' (created meanwhile?); the helper checks it at start');
    exit;
  end;
  if not Exec(ExpandConstant('{sys}\icacls.exe'), '"' + Dir + '" /inheritance:r /grant:r *S-1-5-18:(OI)(CI)F *S-1-5-32-544:(OI)(CI)F',
    '', SW_HIDE, ewWaitUntilTerminated, Code) or (Code <> 0) then
    Problem('Could not restrict ' + Dir, Code);
end;

procedure InstallService();
var
  Common, BinPath: String;
  Code: Integer;
begin
  { The quotes inside binPath= matter: an unquoted path with spaces is a privilege-escalation bug. }
  BinPath := '"\"' + ExpandConstant('{app}\{#HelperExe}') + '\""';
  Common := ' binPath= ' + BinPath + ' start= delayed-auto obj= LocalSystem DisplayName= "Clean My Windows Helper"';
  if ServiceExists() then
    Code := Sc('config ' + ServiceName + Common)
  else
    Code := Sc('create ' + ServiceName + Common);
  if Code <> 0 then begin Problem('Could not register the helper service', Code); exit; end;
  Sc('description ' + ServiceName + ' "Does admin tasks for Clean My Windows. Accepts only fixed operations from signed Clean My Windows apps."');
  Code := Sc('failure ' + ServiceName + ' reset= 86400 actions= restart/5000/restart/60000//');
  if Code <> 0 then Problem('Could not set the helper''s recovery actions', Code);
  Code := Sc('sidtype ' + ServiceName + ' unrestricted');
  if Code <> 0 then Problem('Could not set the helper''s service SID type', Code);
  Code := Sc('start ' + ServiceName);
  { 1056 = already running }
  if (Code <> 0) and (Code <> 1056) then Problem('Could not start the helper service', Code);
end;

procedure CurStepChanged(CurStep: TSetupStep);
begin
  if CurStep = ssPostInstall then
  begin
    SecureDataFolder();
    InstallService();
    if ServiceProblems <> '' then
      SuppressibleMsgBox('Clean My Windows was installed, but its helper service could not be set up:' + CRLF + ServiceProblems + CRLF +
        'Clean My Windows will run, but changes that need administrator rights stay off until this is fixed. ' +
        'Running the installer again usually fixes it.', mbError, MB_OK, IDOK);
  end;
end;

{ ---------- uninstall ---------- }

function AskUninstallChoices(): Boolean;
var
  Form: TSetupForm;
  Intro, HoldsLabel: TNewStaticText;
  UndoBox: TNewCheckBox;
  Restore, Purge: TNewRadioButton;
  OkButton, CancelButton: TNewButton;
  RowTop: Integer;
begin
  Form := CreateCustomForm(ScaleX(460), ScaleY(250), False, True);
  try
    Form.Caption := 'Uninstall Clean My Windows';

    Intro := TNewStaticText.Create(Form);
    Intro.Parent := Form;
    Intro.Left := ScaleX(16); Intro.Top := ScaleY(14); Intro.Width := Form.ClientWidth - ScaleX(32);
    Intro.AutoSize := False; Intro.WordWrap := True; Intro.Height := ScaleY(30);
    Intro.Caption := 'Clean My Windows will be removed from this PC. Choose what happens to the changes it made.';

    UndoBox := TNewCheckBox.Create(Form);
    UndoBox.Parent := Form;
    UndoBox.Left := ScaleX(16); UndoBox.Top := ScaleY(52); UndoBox.Width := Form.ClientWidth - ScaleX(32); UndoBox.Height := ScaleY(18);
    UndoBox.Caption := 'Undo all changes Clean My Windows made (settings go back to how they were)';
    UndoBox.Checked := False;

    HoldsLabel := TNewStaticText.Create(Form);
    HoldsLabel.Parent := Form;
    HoldsLabel.Left := ScaleX(16); HoldsLabel.Top := ScaleY(86); HoldsLabel.Width := Form.ClientWidth - ScaleX(32);
    HoldsLabel.Caption := 'Files it cleaned in the last 7 days and is still holding:';

    RowTop := ScaleY(106);
    Restore := TNewRadioButton.Create(Form);
    Restore.Parent := Form;
    Restore.Left := ScaleX(28); Restore.Top := RowTop; Restore.Width := Form.ClientWidth - ScaleX(44); Restore.Height := ScaleY(18);
    Restore.Caption := 'Put them back where they were';
    Restore.Checked := True;

    Purge := TNewRadioButton.Create(Form);
    Purge.Parent := Form;
    Purge.Left := ScaleX(28); Purge.Top := RowTop + ScaleY(22); Purge.Width := Form.ClientWidth - ScaleX(44); Purge.Height := ScaleY(18);
    Purge.Caption := 'Delete them now';

    OkButton := TNewButton.Create(Form);
    OkButton.Parent := Form;
    OkButton.Caption := 'Uninstall';
    OkButton.Width := ScaleX(90); OkButton.Height := ScaleY(25);
    OkButton.Left := Form.ClientWidth - ScaleX(16 + 90 + 8 + 90); OkButton.Top := Form.ClientHeight - ScaleY(25 + 14);
    OkButton.ModalResult := mrOk; OkButton.Default := True;

    CancelButton := TNewButton.Create(Form);
    CancelButton.Parent := Form;
    CancelButton.Caption := 'Cancel';
    CancelButton.Width := ScaleX(90); CancelButton.Height := ScaleY(25);
    CancelButton.Left := Form.ClientWidth - ScaleX(16 + 90); CancelButton.Top := OkButton.Top;
    CancelButton.ModalResult := mrCancel; CancelButton.Cancel := True;

    Result := Form.ShowModal() = mrOk;
    if Result then
    begin
      UndoAll := UndoBox.Checked;
      if Restore.Checked then HoldsChoice := 'restore' else HoldsChoice := 'purge';
    end;
  finally
    Form.Free();
  end;
end;

function InitializeUninstall(): Boolean;
begin
  Result := True;
  UndoAll := HasSwitch('/UNDOALL');
  HoldsChoice := Lowercase(ExpandConstant('{param:HOLDS|keep}'));
  if (HoldsChoice <> 'restore') and (HoldsChoice <> 'purge') then HoldsChoice := 'keep';
  if not UninstallSilent() then
    Result := AskUninstallChoices();
end;

{ Runs the helper's own --undo-all / --holds while its files are still there and the service is stopped.
  Returns the helper's exit code (0 done, 1 done with problems, 2 refused), or -1 when it didn't run. }
function RunHelperCleanup(const LogFile: String): Integer;
var
  Args: String;
  Code: Integer;
begin
  Result := 0;
  Args := '--holds=' + HoldsChoice;
  if UndoAll then Args := '--undo-all ' + Args;
  if (not UndoAll) and (HoldsChoice = 'keep') then exit;
  if not FileExists(ExpandConstant('{app}\{#HelperExe}')) then begin Result := -1; exit; end;
  if not Exec(ExpandConstant('{cmd}'), '/c ""' + ExpandConstant('{app}\{#HelperExe}') + '" ' + Args + ' > "' + LogFile + '" 2>&1"',
    '', SW_HIDE, ewWaitUntilTerminated, Code) then
    Code := -1;
  Log('helper ' + Args + ' -> ' + IntToStr(Code) + ' (log: ' + LogFile + ')');
  Result := Code;
end;

{ The app's per-user entries: the Run value written by "Start Clean My Windows when I sign in" (in every loaded user
  hive) and the Scheduled care tasks ("Clean My Windows Scheduled Care <SID>", one per account). Both would only
  point at a missing exe, but they shouldn't outlive the app. }
procedure RemovePerUserEntries();
begin
  PowerShell('Get-ScheduledTask -TaskName ''Clean My Windows Scheduled Care *'' -ErrorAction SilentlyContinue | ' +
    'Unregister-ScheduledTask -Confirm:$false -ErrorAction SilentlyContinue; ' +
    'Get-ChildItem Registry::HKEY_USERS -ErrorAction SilentlyContinue | ForEach-Object { ' +
    'Remove-ItemProperty -Path (''Registry::'' + $_.Name + ''\Software\Microsoft\Windows\CurrentVersion\Run'') ' +
    '-Name ''{#AppName}'' -ErrorAction SilentlyContinue }');
end;

procedure CurUninstallStepChanged(CurUninstallStep: TUninstallStep);
var
  LogFile, DataDir: String;
  Code: Integer;
begin
  DataDir := ExpandConstant('{commonappdata}\Clean My Windows');
  if CurUninstallStep = usUninstall then
  begin
    CloseApp();
    RemovePerUserEntries();
    StopService();
    LogFile := AddBackslash(GetTempDir()) + 'CleanMyWindows-uninstall.log';
    Code := RunHelperCleanup(LogFile);
    if ServiceExists() then Sc('delete ' + ServiceName);

    if Code <> 0 then
      SuppressibleMsgBox('Some changes could not be undone, or some held files could not be handled. ' +
        'Details are in ' + LogFile + '.' + CRLF + CRLF + 'The change history is kept in ' + DataDir +
        ', so installing Clean My Windows again lets you undo the rest.', mbInformation, MB_OK, IDOK)
    { Everything undone and the hold handled: nothing left worth keeping. Otherwise the journal stays, so a later
      install can still undo what this one changed. }
    else if UndoAll and (HoldsChoice <> 'keep') then
    begin
      if not DelTree(DataDir, True, True, True) then Log('could not remove ' + DataDir);
    end;
  end;
end;
