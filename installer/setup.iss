; Ryzen CCD Priority Utility — Inno Setup 6 Installer Script
; Includes prerequisite check & guided download wizard for Visual C++ 2015–2022 Redistributable (x64).
; Compile via:
;   ISCC.exe /DMyAppVersion=1.0.0 /DPublishDir=..\publish\win-x64 installer\setup.iss

#ifndef MyAppVersion
  #define MyAppVersion "1.0.0"
#endif

#ifndef PublishDir
  #define PublishDir "..\publish\win-x64"
#endif

#define MyAppName "Ryzen CCD Priority Utility"
#define MyAppPublisher "Ryzen CCD Priority Utility"
#define MyAppExeName "RyzenCcdPriority.exe"
#define MyAppId "{{8E5D8B1E-2D9C-4E19-9F42-5C3D7A0B11A0}"
#define MyAppDataSubdir "RyzenCCDPriorityUtility"
#define VcRedistUrl "https://aka.ms/vs/17/release/vc_redist.x64.exe"
#define VcRedistFileName "vc_redist.x64.exe"

[Setup]
AppId={#MyAppId}
AppName={#MyAppName}
AppVersion={#MyAppVersion}
AppVerName={#MyAppName} v{#MyAppVersion}
AppPublisher={#MyAppPublisher}
DefaultDirName={autopf}\{#MyAppName}
DefaultGroupName={#MyAppName}
UsePreviousAppDir=yes
UsePreviousGroup=yes
UsePreviousTasks=yes
DirExistsWarning=no
CloseApplications=yes
CloseApplicationsFilter={#MyAppExeName}
RestartApplications=no
AllowNoIcons=yes
MinVersion=10.0.17763
OutputDir=..\Output
OutputBaseFilename=RyzenCCDPriorityUtility-Setup-v{#MyAppVersion}
SetupIconFile=..\assets\app.ico
UninstallDisplayIcon={app}\{#MyAppExeName}
UninstallDisplayName={#MyAppName}
Compression=lzma2/ultra64
SolidCompression=yes
WizardStyle=modern
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
PrivilegesRequired=lowest
PrivilegesRequiredOverridesAllowed=dialog
VersionInfoVersion={#MyAppVersion}.0
VersionInfoProductVersion={#MyAppVersion}.0
VersionInfoProductName={#MyAppName}
VersionInfoDescription={#MyAppName} Setup

[Languages]
Name: "english"; MessagesFile: "compiler:Default.isl"

[Tasks]
Name: "startmenuicon"; Description: "Create a &Start Menu shortcut"; GroupDescription: "Shortcuts:"
Name: "desktopicon"; Description: "Create a &Desktop shortcut"; GroupDescription: "Shortcuts:"; Flags: unchecked
Name: "autostart"; Description: "Start automatically on Windows startup (minimized to tray)"; GroupDescription: "Startup:"; Flags: unchecked

[Files]
Source: "{#PublishDir}\*"; DestDir: "{app}"; Flags: ignoreversion recursesubdirs createallsubdirs

[Icons]
Name: "{group}\{#MyAppName}"; Filename: "{app}\{#MyAppExeName}"; IconFilename: "{app}\Assets\app.ico"; Tasks: startmenuicon
Name: "{group}\Diagnostic Logs"; Filename: "{app}\{#MyAppExeName}"; Parameters: "--open-logs"; Tasks: startmenuicon
Name: "{group}\Uninstall {#MyAppName}"; Filename: "{uninstallexe}"; Tasks: startmenuicon
Name: "{autodesktop}\{#MyAppName}"; Filename: "{app}\{#MyAppExeName}"; IconFilename: "{app}\Assets\app.ico"; Tasks: desktopicon

[Registry]
Root: HKCU; Subkey: "Software\Microsoft\Windows\CurrentVersion\Run"; ValueType: string; ValueName: "RyzenCCDPriorityUtility"; ValueData: """{app}\{#MyAppExeName}"" --minimized"; Flags: uninsdeletevalue; Tasks: autostart

[Run]
Filename: "{app}\{#MyAppExeName}"; Description: "Launch {#MyAppName}"; Flags: nowait postinstall skipifsilent

[Code]
var
  PrereqPage: TInputOptionWizardPage;
  DownloadPage: TDownloadWizardPage;
  NeedVcRedist: Boolean;
  VcRedistDownloaded: Boolean;
  IsUpgradeInstall: Boolean;
  ExistingVersion: String;
  ExistingInstallDir: String;

function GetUninstallKey(): String;
begin
  Result := 'Software\Microsoft\Windows\CurrentVersion\Uninstall\{8E5D8B1E-2D9C-4E19-9F42-5C3D7A0B11A0}_is1';
end;

function DetectExistingInstallation(var VersionOut, InstallDirOut: String): Boolean;
var
  KeyPath: String;
begin
  Result := False;
  VersionOut := '';
  InstallDirOut := '';
  KeyPath := GetUninstallKey();

  if RegQueryStringValue(HKCU, KeyPath, 'DisplayVersion', VersionOut) then
  begin
    RegQueryStringValue(HKCU, KeyPath, 'InstallLocation', InstallDirOut);
    Result := True;
    Exit;
  end;

  if RegQueryStringValue(HKLM64, KeyPath, 'DisplayVersion', VersionOut) then
  begin
    RegQueryStringValue(HKLM64, KeyPath, 'InstallLocation', InstallDirOut);
    Result := True;
    Exit;
  end;

  if RegQueryStringValue(HKLM32, KeyPath, 'DisplayVersion', VersionOut) then
  begin
    RegQueryStringValue(HKLM32, KeyPath, 'InstallLocation', InstallDirOut);
    Result := True;
    Exit;
  end;
end;

function ParseVersionPart(var VerStr: String): Integer;
var
  DotPos: Integer;
  Part: String;
begin
  DotPos := Pos('.', VerStr);
  if DotPos > 0 then
  begin
    Part := Copy(VerStr, 1, DotPos - 1);
    Delete(VerStr, 1, DotPos);
  end
  else
  begin
    Part := VerStr;
    VerStr := '';
  end;
  Result := StrToIntDef(Part, 0);
end;

function CompareVersions(V1, V2: String): Integer;
var
  I, A, B: Integer;
begin
  Result := 0;
  for I := 1 to 4 do
  begin
    A := ParseVersionPart(V1);
    B := ParseVersionPart(V2);
    if A < B then
    begin
      Result := -1;
      Exit;
    end
    else if A > B then
    begin
      Result := 1;
      Exit;
    end;
  end;
end;

function InitializeSetup(): Boolean;
var
  Cmp: Integer;
begin
  Result := True;
  IsUpgradeInstall := DetectExistingInstallation(ExistingVersion, ExistingInstallDir);

  if IsUpgradeInstall and (ExistingVersion <> '') then
  begin
    Cmp := CompareVersions('{#MyAppVersion}', ExistingVersion);
    if Cmp < 0 then
    begin
      if MsgBox('A newer version of {#MyAppName} (v' + ExistingVersion + ') is already installed.' + #13#10 +
                'This installer is v{#MyAppVersion}.' + #13#10 + #13#10 +
                'Do you want to downgrade to v{#MyAppVersion}?',
                mbConfirmation, MB_YESNO or MB_DEFBUTTON2) <> IDYES then
      begin
        Result := False;
      end;
    end;
  end;
end;

function IsRunningProcessFound(const ExeName: String): Boolean;
var
  ResultCode: Integer;
begin
  Result := False;
  if Exec(ExpandConstant('{cmd}'), '/C tasklist /FI "IMAGENAME eq ' + ExeName + '" /NH | findstr /I "' + ExeName + '" >nul',
          '', SW_HIDE, ewWaitUntilTerminated, ResultCode) then
  begin
    Result := (ResultCode = 0);
  end;
end;

function PrepareToInstall(var NeedsRestart: Boolean): String;
var
  ResultCode: Integer;
  Attempts: Integer;
begin
  Result := '';

  // System-tray instances may not respond to Restart Manager alone; stop gracefully before replacing files.
  if IsRunningProcessFound('{#MyAppExeName}') then
  begin
    if not WizardSilent then
    begin
      if MsgBox('{#MyAppName} is currently running (possibly in the system tray).' + #13#10 + #13#10 +
                'Setup needs to close it before updating. Your saved CCD rules and settings will be preserved.' + #13#10 + #13#10 +
                'Click OK to close it and continue, or Cancel to exit.',
                mbInformation, MB_OKCANCEL) <> IDOK then
      begin
        Result := 'Setup cancelled because {#MyAppName} is still running.';
        Exit;
      end;
    end;

    Exec(ExpandConstant('{sys}\taskkill.exe'), '/IM {#MyAppExeName} /T', '', SW_HIDE, ewWaitUntilTerminated, ResultCode);
    for Attempts := 1 to 10 do
    begin
      if not IsRunningProcessFound('{#MyAppExeName}') then
        Break;
      Sleep(300);
    end;

    if IsRunningProcessFound('{#MyAppExeName}') then
    begin
      Exec(ExpandConstant('{sys}\taskkill.exe'), '/IM {#MyAppExeName} /T /F', '', SW_HIDE, ewWaitUntilTerminated, ResultCode);
      Sleep(500);
    end;

    if IsRunningProcessFound('{#MyAppExeName}') then
    begin
      Result := 'Could not close running {#MyAppName}. Please exit it from the system tray and run Setup again.';
      Exit;
    end;
  end;
end;

function IsVcRedistX64Installed(): Boolean;
var
  Installed: Cardinal;
  Major: Cardinal;
begin
  Result := False;
  if RegQueryDWordValue(HKLM64, 'SOFTWARE\Microsoft\VisualStudio\14.0\VC\Runtimes\X64', 'Installed', Installed) and
     RegQueryDWordValue(HKLM64, 'SOFTWARE\Microsoft\VisualStudio\14.0\VC\Runtimes\X64', 'Major', Major) then
  begin
    if (Installed = 1) and (Major >= 14) then
    begin
      Result := True;
      Exit;
    end;
  end;

  if FileExists(ExpandConstant('{sys}\vcruntime140.dll')) and
     FileExists(ExpandConstant('{sys}\vcruntime140_1.dll')) and
     FileExists(ExpandConstant('{sys}\msvcp140.dll')) then
  begin
    Result := True;
  end;
end;

function OnDownloadProgress(const Url, FileName: String; const Progress, ProgressMax: Int64): Boolean;
begin
  if ProgressMax <> 0 then
    Log(Format('Downloading %s: %d of %d bytes', [FileName, Progress, ProgressMax]));
  Result := True;
end;

procedure InitializeWizard();
var
  Cmp: Integer;
begin
  if IsUpgradeInstall then
  begin
    if ExistingVersion <> '' then
      Cmp := CompareVersions('{#MyAppVersion}', ExistingVersion)
    else
      Cmp := 1;

    if Cmp > 0 then
    begin
      WizardForm.Caption := '{#MyAppName} — Update to v{#MyAppVersion}';
      WizardForm.WelcomeLabel1.Caption := 'Update {#MyAppName}';
      WizardForm.WelcomeLabel2.Caption :=
        'An existing installation was detected on this computer.' + #13#10 + #13#10 +
        'Installed version:  v' + ExistingVersion + #13#10 +
        'New version:        v{#MyAppVersion}' + #13#10 + #13#10 +
        'Setup will update the app in place, close any running tray instance, and preserve all saved CCD rules and settings.';
    end
    else if Cmp = 0 then
    begin
      WizardForm.Caption := '{#MyAppName} — Reinstall / Repair v{#MyAppVersion}';
      WizardForm.WelcomeLabel1.Caption := 'Reinstall / Repair {#MyAppName}';
      WizardForm.WelcomeLabel2.Caption :=
        'Version v{#MyAppVersion} is already installed on this computer.' + #13#10 + #13#10 +
        'Setup will repair the installation in place and preserve all saved CCD rules and settings.';
    end
    else
    begin
      WizardForm.Caption := '{#MyAppName} — Downgrade to v{#MyAppVersion}';
      WizardForm.WelcomeLabel1.Caption := 'Downgrade {#MyAppName}';
      WizardForm.WelcomeLabel2.Caption :=
        'Installed version:  v' + ExistingVersion + #13#10 +
        'Selected version:   v{#MyAppVersion}' + #13#10 + #13#10 +
        'Setup will replace the installed binaries while preserving your saved CCD rules and settings.';
    end;

    if (ExistingInstallDir <> '') and DirExists(ExistingInstallDir) then
      WizardForm.DirEdit.Text := ExistingInstallDir;
  end;

  NeedVcRedist := not IsVcRedistX64Installed();
  VcRedistDownloaded := False;

  if NeedVcRedist then
  begin
    PrereqPage := CreateInputOptionPage(
      wpWelcome,
      'Missing Prerequisites Detected',
      'Microsoft Visual C++ 2015–2022 Redistributable (x64) is required.',
      'Ryzen CCD Priority Utility needs the Microsoft Visual C++ x64 runtime to launch without crashing.' + #13#10 + #13#10 +
      'Choose how you would like to install it:',
      False, False);

    PrereqPage.Add('Download and install Visual C++ Redistributable (x64) now (recommended)');
    PrereqPage.Add('Open official Microsoft download page in my browser');
    PrereqPage.Values[0] := True;
    PrereqPage.Values[1] := False;

    DownloadPage := CreateDownloadPage(
      'Downloading Prerequisites',
      'Downloading Microsoft Visual C++ 2015–2022 Redistributable (x64) from Microsoft...',
      @OnDownloadProgress);
  end;
end;

function NextButtonClick(CurPageID: Integer): Boolean;
var
  ErrorCode: Integer;
begin
  Result := True;

  if NeedVcRedist and (CurPageID = PrereqPage.ID) then
  begin
    if PrereqPage.Values[1] then
    begin
      ShellExec('open', '{#VcRedistUrl}', '', '', SW_SHOWNORMAL, ewNoWait, ErrorCode);
    end;

    if PrereqPage.Values[0] and (not VcRedistDownloaded) then
    begin
      DownloadPage.Clear;
      DownloadPage.Add('{#VcRedistUrl}', '{#VcRedistFileName}', '');
      DownloadPage.Show;
      try
        try
          DownloadPage.Download;
          VcRedistDownloaded := True;
        except
          if DownloadPage.AbortedByUser then
            Log('Prerequisite download aborted by user.')
          else
          begin
            if MsgBox('Could not download Visual C++ Redistributable (x64):' + #13#10 +
                      GetExceptionMessage + #13#10 + #13#10 +
                      'Do you want to open the download page in your browser instead?',
                      mbError, MB_YESNO) = IDYES then
            begin
              ShellExec('open', '{#VcRedistUrl}', '', '', SW_SHOWNORMAL, ewNoWait, ErrorCode);
            end;
          end;
          Result := False;
        end;
      finally
        DownloadPage.Hide;
      end;
    end;
  end;
end;

procedure CurStepChanged(CurStep: TSetupStep);
var
  RedistPath: String;
  ResultCode: Integer;
begin
  if (CurStep = ssPostInstall) and VcRedistDownloaded then
  begin
    RedistPath := ExpandConstant('{tmp}\{#VcRedistFileName}');
    if FileExists(RedistPath) then
    begin
      WizardForm.StatusLabel.Caption := 'Installing Microsoft Visual C++ 2015–2022 Redistributable (x64)...';
      if not ShellExec('runas', RedistPath, '/install /passive /norestart', '', SW_SHOWNORMAL, ewWaitUntilTerminated, ResultCode) then
      begin
        MsgBox('Failed to launch the Visual C++ Redistributable installer (code ' + IntToStr(ResultCode) + ').' + #13#10 +
               'You can download and install it manually from:' + #13#10 + '{#VcRedistUrl}',
               mbError, MB_OK);
      end
      else if (ResultCode <> 0) and (ResultCode <> 3010) and (ResultCode <> 1638) then
      begin
        MsgBox('Visual C++ Redistributable installer exited with code ' + IntToStr(ResultCode) + '.' + #13#10 +
               'If the app fails to launch, please run vc_redist.x64.exe manually.',
               mbInformation, MB_OK);
      end;
    end;
  end;
end;

procedure CurUninstallStepChanged(CurUninstallStep: TUninstallStep);
var
  DataDir: String;
begin
  if CurUninstallStep = usPostUninstall then
  begin
    DataDir := ExpandConstant('{userappdata}\{#MyAppDataSubdir}');
    if DirExists(DataDir) then
    begin
      if MsgBox('Do you want to remove your saved CCD rules, settings, and diagnostic logs?' + #13#10 + #13#10 +
                DataDir + #13#10 + #13#10 +
                'Click No to keep them for future reinstalls.',
                mbConfirmation, MB_YESNO or MB_DEFBUTTON2) = IDYES then
      begin
        DelTree(DataDir, True, True, True);
      end;
    end;
  end;
end;
