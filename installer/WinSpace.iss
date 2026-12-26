; WinSpace installer (Inno Setup 6). Built by build-release.ps1, which passes AppVersion and the folders:
;   ISCC /DAppVersion=1.0.0 /DPublishDir=...\artifacts\publish /DOutputDir=...\artifacts installer\WinSpace.iss
; Installs for the current user only: no admin rights, into %LOCALAPPDATA%\Programs\WinSpace.

#ifndef AppVersion
  #define AppVersion "0.0.0"
#endif
#ifndef PublishDir
  #define PublishDir "..\artifacts\publish"
#endif
#ifndef OutputDir
  #define OutputDir "..\artifacts"
#endif

#define AppName "WinSpace"
#define AppExe "WinSpace.exe"

[Setup]
; Never change AppId: it ties upgrades and the uninstaller to earlier installs.
AppId={{5B7C2E7A-3F1D-4C55-9A0B-8E6D4F2A9C31}
AppName={#AppName}
AppVersion={#AppVersion}
AppVerName={#AppName} {#AppVersion}
AppPublisher={#AppName}
VersionInfoVersion={#AppVersion}
VersionInfoDescription={#AppName} Setup
DefaultDirName={localappdata}\Programs\{#AppName}
DefaultGroupName={#AppName}
DisableProgramGroupPage=yes
DisableDirPage=auto
PrivilegesRequired=lowest
PrivilegesRequiredOverridesAllowed=dialog
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
MinVersion=10.0.19041
OutputDir={#OutputDir}
OutputBaseFilename={#AppName}-Setup-{#AppVersion}
SetupIconFile=..\src\WinSpace.App\Assets\WinSpace.ico
UninstallDisplayIcon={app}\{#AppExe}
UninstallDisplayName={#AppName}
Compression=lzma2/ultra64
SolidCompression=yes
LZMANumBlockThreads=4
WizardStyle=modern
; WinSpace (and its grammar checker) are closed before files are replaced, and started again after.
CloseApplications=force
CloseApplicationsFilter=*.exe,*.dll
RestartApplications=no

[Languages]
Name: "english"; MessagesFile: "compiler:Default.isl"

[Tasks]
Name: "desktopicon"; Description: "Create a &desktop shortcut"; GroupDescription: "Shortcuts:"; Flags: unchecked
Name: "autostart"; Description: "Start {#AppName} when I sign in to Windows"; GroupDescription: "Start-up:"

[Files]
Source: "{#PublishDir}\*"; DestDir: "{app}"; Flags: ignoreversion recursesubdirs createallsubdirs
Source: "..\README.md"; DestDir: "{app}"; Flags: ignoreversion
Source: "..\THIRD-PARTY-NOTICES.md"; DestDir: "{app}"; Flags: ignoreversion
Source: "..\LICENSE"; DestDir: "{app}"; DestName: "LICENSE.txt"; Flags: ignoreversion

[InstallDelete]
; Files a newer version no longer ships.
Type: filesandordirs; Name: "{app}\*.pdb"

[Icons]
Name: "{autoprograms}\{#AppName}"; Filename: "{app}\{#AppExe}"; Comment: "Quick bar, panel, screenshots and more"
Name: "{autodesktop}\{#AppName}"; Filename: "{app}\{#AppExe}"; Tasks: desktopicon

[Registry]
; The same value WinSpace's own "Start with Windows" switch writes, so the two agree.
Root: HKCU; Subkey: "Software\Microsoft\Windows\CurrentVersion\Run"; ValueType: string; ValueName: "{#AppName}"; \
    ValueData: """{app}\{#AppExe}"""; Tasks: autostart

[Run]
Filename: "{app}\{#AppExe}"; Description: "Start {#AppName} now"; Flags: nowait postinstall skipifsilent

[UninstallRun]
; Stop this install's WinSpace and grammar checker (not a copy running from elsewhere) so its files can be removed.
Filename: "powershell.exe"; Parameters: "-NoProfile -NonInteractive -Command ""Get-Process WinSpace,harper-ls -ErrorAction SilentlyContinue | Where-Object {{ $_.Path -like '{app}\*' } | Stop-Process -Force"""; \
    Flags: runhidden waituntilterminated; RunOnceId: "StopWinSpace"

[Code]
const
  RunKey = 'Software\Microsoft\Windows\CurrentVersion\Run';
  DotNetPage = 'https://dotnet.microsoft.com/download/dotnet/10.0';

// WinSpace runs on the .NET 10 Desktop Runtime (x64): look for any 10.x in the shared runtime folder.
function HasDesktopRuntime10(): Boolean;
var
  Find: TFindRec;
  Base: String;
begin
  Result := False;
#ifdef SimulateNoDotNet
  Exit; // test build (ISCC /DSimulateNoDotNet): act as if the runtime is missing
#endif
  Base := ExpandConstant('{commonpf64}\dotnet\shared\Microsoft.WindowsDesktop.App\');
  if FindFirst(Base + '10.*', Find) then
  try
    repeat
      if (Find.Attributes and FILE_ATTRIBUTE_DIRECTORY) <> 0 then
        if FileExists(Base + Find.Name + '\PresentationFramework.dll') then
          Result := True;
    until Result or not FindNext(Find);
  finally
    FindClose(Find);
  end;
end;

function InitializeSetup(): Boolean;
var
  ErrorCode: Integer;
  Answer: Integer;
begin
  Result := True;
  if HasDesktopRuntime10() then Exit;
  Answer := SuppressibleMsgBox(
    '{#AppName} needs the .NET 10 Desktop Runtime (x64), which isn''t on this PC yet.' + #13#10 + #13#10 +
    'Yes: open Microsoft''s download page (get ".NET Desktop Runtime 10" for x64, install it, then run this setup again).' + #13#10 +
    'No: install {#AppName} anyway (it won''t start until the runtime is installed).' + #13#10 +
    'Cancel: stop.',
    mbConfirmation, MB_YESNOCANCEL, IDNO);
  if Answer = IDYES then
  begin
    ShellExec('open', DotNetPage, '', '', SW_SHOWNORMAL, ewNoWait, ErrorCode);
    Result := False;
  end
  else if Answer = IDCANCEL then
    Result := False;
end;

// Start-up entry: remove it only when it points at this install (a copy run from elsewhere keeps its own).
procedure CurUninstallStepChanged(CurUninstallStep: TUninstallStep);
var
  Value: String;
begin
  if CurUninstallStep = usPostUninstall then
  begin
    if RegQueryStringValue(HKCU, RunKey, '{#AppName}', Value) then
      if Pos(Lowercase(ExpandConstant('{app}')), Lowercase(Value)) > 0 then
        RegDeleteValue(HKCU, RunKey, '{#AppName}');
    SuppressibleMsgBox('{#AppName} is removed. Your settings, screenshots and recordings are kept in ' +
      ExpandConstant('{%USERPROFILE}') + '\.winspace — delete that folder to remove them too.', mbInformation, MB_OK, IDOK);
  end;
end;

// Upgrades and repairs: "Start when I sign in" starts ticked only if it's on now (or on a first install).
procedure CurPageChanged(CurPageID: Integer);
var
  Value: String;
  I: Integer;
begin
  if (CurPageID = wpSelectTasks) and (WizardForm.PrevAppDir <> '') then
  begin
    for I := 0 to WizardForm.TasksList.Items.Count - 1 do
      if Pos('Start {#AppName} when', WizardForm.TasksList.ItemCaption[I]) = 1 then
        WizardForm.TasksList.Checked[I] := RegQueryStringValue(HKCU, RunKey, '{#AppName}', Value);
  end;
end;
