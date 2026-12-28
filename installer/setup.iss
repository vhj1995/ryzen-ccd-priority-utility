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
begin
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
  RedistPath: String;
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
