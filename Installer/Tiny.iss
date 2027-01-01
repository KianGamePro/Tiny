; Build with Inno Setup 7 (free): https://jrsoftware.org/isdl.php
; Easiest: run build-installer.ps1 in the project folder.
#define AppName "Tiny"
#ifndef AppVersion
  #define AppVersion "1.1.0"
#endif
#define AppExe "Tiny.exe"
#ifndef PublishDir
  #define PublishDir "..\bin\x64\Release\net8.0-windows10.0.22621.0\win-x64\publish"
#endif
; The Windows 11 menu add-on is only offered when the build produced it.
#if FileExists(AddBackslash(PublishDir) + "Shell\Tiny.msix")
  #define HaveShell
#endif

[Setup]
AppId={{446F91A4-60E9-47A5-94FA-4DCA03230990}
AppName={#AppName}
AppVersion={#AppVersion}
AppPublisher={#AppName}
DefaultDirName={autopf}\{#AppName}
DefaultGroupName={#AppName}
DisableProgramGroupPage=yes
OutputDir=Output
OutputBaseFilename=TinySetup
SetupIconFile=..\Assets\Tiny.ico
UninstallDisplayIcon={app}\{#AppExe}
Compression=lzma2/max
SolidCompression=yes
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
PrivilegesRequired=lowest
ChangesAssociations=yes
CloseApplications=yes
#if Ver >= 0x07000000
; Inno Setup 7 builds a 32-bit installer by default; ask for 64-bit.
SetupArchitecture=x64
; Always the white/light look, even when Windows is in dark mode.
WizardStyle=modern light
#else
WizardStyle=modern
#endif

[Tasks]
Name: "associate"; Description: "Open .tiny files with Tiny"; GroupDescription: "File association:"
Name: "contextmenu"; Description: "Add classic right-click menu entries (Compress to Tiny, Restore original)"; GroupDescription: "Explorer:"
#ifdef HaveShell
Name: "win11menu"; Description: "Show Compress to Tiny / Restore original in the Windows 11 right-click menu (needs .NET 8; asks for administrator permission once)"; GroupDescription: "Explorer:"; MinVersion: 10.0.22000
#endif
Name: "desktopicon"; Description: "Create a desktop shortcut"; GroupDescription: "Shortcuts:"; Flags: unchecked

[Files]
Source: "{#PublishDir}\*"; DestDir: "{app}"; Flags: ignoreversion recursesubdirs createallsubdirs
#ifdef HaveShell
Source: "{#PublishDir}\Shell\ShellMenu.ps1"; DestDir: "{tmp}"; Flags: dontcopy
#endif
Source: "RemoveModernContextMenu.ps1"; DestDir: "{app}"; Flags: ignoreversion

[InstallDelete]
Type: files; Name: "{app}\TinyContextMenu.cer"
Type: files; Name: "{app}\TinyShellExtension.dll"
Type: files; Name: "{app}\TinyShellExtension.deps.json"
Type: files; Name: "{app}\TinyShellExtension.runtimeconfig.json"
Type: files; Name: "{app}\TinyShellExtension.comhost.dll"

[Icons]
Name: "{autoprograms}\{#AppName}"; Filename: "{app}\{#AppExe}"
Name: "{autodesktop}\{#AppName}"; Filename: "{app}\{#AppExe}"; Tasks: desktopicon

[Registry]
Root: HKA; Subkey: "Software\Classes\.tiny"; ValueType: string; ValueData: "Tiny.File"; Flags: uninsdeletevalue; Tasks: associate
Root: HKA; Subkey: "Software\Classes\Tiny.File"; ValueType: string; ValueData: "Tiny file"; Flags: uninsdeletekey; Tasks: associate
Root: HKA; Subkey: "Software\Classes\Tiny.File\DefaultIcon"; ValueType: string; ValueData: "{app}\Assets\TinyFile.ico"; Tasks: associate
Root: HKA; Subkey: "Software\Classes\Tiny.File\shell\open\command"; ValueType: string; ValueData: """{app}\{#AppExe}"" ""%1"""; Tasks: associate
Root: HKA; Subkey: "Software\Classes\*\shell\TinyCompress"; ValueType: string; ValueData: "Compress to Tiny"; Flags: uninsdeletekey; Tasks: contextmenu
Root: HKA; Subkey: "Software\Classes\*\shell\TinyCompress"; ValueType: string; ValueName: "Icon"; ValueData: "{app}\{#AppExe},0"; Tasks: contextmenu
Root: HKA; Subkey: "Software\Classes\*\shell\TinyCompress"; ValueType: string; ValueName: "AppliesTo"; ValueData: "NOT System.FileExtension:="".tiny"""; Tasks: contextmenu
Root: HKA; Subkey: "Software\Classes\*\shell\TinyCompress\command"; ValueType: string; ValueData: """{app}\{#AppExe}"" --compress ""%1"""; Tasks: contextmenu
Root: HKA; Subkey: "Software\Classes\SystemFileAssociations\.tiny\shell\restoreOriginal"; ValueType: string; ValueData: "Restore original"; Flags: uninsdeletekey; Tasks: contextmenu
Root: HKA; Subkey: "Software\Classes\SystemFileAssociations\.tiny\shell\restoreOriginal"; ValueType: string; ValueName: "Icon"; ValueData: "{app}\{#AppExe},0"; Tasks: contextmenu
Root: HKA; Subkey: "Software\Classes\SystemFileAssociations\.tiny\shell\restoreOriginal\command"; ValueType: string; ValueData: """{app}\{#AppExe}"" --extract ""%1"""; Tasks: contextmenu
; Remove submenu keys left by previous modern-menu experiments.
Root: HKA; Subkey: "Software\Classes\*\shell\TinyModernMenu"; Flags: deletekey; Tasks: contextmenu
Root: HKA; Subkey: "Software\Classes\Tiny.File\shell\TinyModernMenu"; Flags: deletekey; Tasks: contextmenu
Root: HKA; Subkey: "Software\Microsoft\Windows\CurrentVersion\Explorer\CommandStore\shell\TinyModernCompress"; Flags: deletekey; Tasks: contextmenu
Root: HKA; Subkey: "Software\Microsoft\Windows\CurrentVersion\Explorer\CommandStore\shell\TinyModernExtract"; Flags: deletekey; Tasks: contextmenu
Root: HKA; Subkey: "Software\Classes\Tiny.File\shell\extract"; Flags: deletekey; Tasks: contextmenu
; Clean up entries left by an earlier install if the user unchecks the Explorer task.
Root: HKA; Subkey: "Software\Classes\*\shell\TinyCompress"; Flags: deletekey; Tasks: not contextmenu
Root: HKA; Subkey: "Software\Classes\SystemFileAssociations\.tiny\shell\restoreOriginal"; Flags: deletekey; Tasks: not contextmenu
Root: HKA; Subkey: "Software\Classes\Tiny.File\shell\extract"; Flags: deletekey; Tasks: not contextmenu
Root: HKA; Subkey: "Software\Classes\*\shell\TinyModernMenu"; Flags: deletekey; Tasks: not contextmenu
Root: HKA; Subkey: "Software\Classes\Tiny.File\shell\TinyModernMenu"; Flags: deletekey; Tasks: not contextmenu
Root: HKA; Subkey: "Software\Microsoft\Windows\CurrentVersion\Explorer\CommandStore\shell\TinyModernCompress"; Flags: deletekey; Tasks: not contextmenu
Root: HKA; Subkey: "Software\Microsoft\Windows\CurrentVersion\Explorer\CommandStore\shell\TinyModernExtract"; Flags: deletekey; Tasks: not contextmenu

[Run]
Filename: "{sys}\WindowsPowerShell\v1.0\powershell.exe"; Parameters: "-NoLogo -NoProfile -ExecutionPolicy Bypass -File ""{app}\RemoveModernContextMenu.ps1"""; Description: "Remove obsolete Windows 11 menu registration"; StatusMsg: "Removing obsolete Windows 11 menu..."; Flags: runhidden waituntilterminated
#ifdef HaveShell
Filename: "{sys}\WindowsPowerShell\v1.0\powershell.exe"; Parameters: "-NoLogo -NoProfile -ExecutionPolicy Bypass -File ""{app}\Shell\ShellMenu.ps1"" -Mode Install -AppDir ""{app}"""; StatusMsg: "Setting up the Windows 11 menu..."; Flags: runhidden waituntilterminated; Tasks: win11menu; Check: InstallWin11Interactive
Filename: "{sys}\WindowsPowerShell\v1.0\powershell.exe"; Parameters: "-NoLogo -NoProfile -ExecutionPolicy Bypass -File ""{app}\Shell\ShellMenu.ps1"" -Mode Install -AppDir ""{app}"" -Quiet"; StatusMsg: "Setting up the Windows 11 menu..."; Flags: runhidden waituntilterminated; Tasks: win11menu; Check: InstallWin11Silent
Filename: "{sys}\WindowsPowerShell\v1.0\powershell.exe"; Parameters: "-NoLogo -NoProfile -ExecutionPolicy Bypass -File ""{app}\Shell\ShellMenu.ps1"" -Mode Remove -Quiet"; Flags: runhidden waituntilterminated; Tasks: not win11menu
#endif
Filename: "{app}\{#AppExe}"; Description: "Launch Tiny"; Flags: nowait postinstall skipifsilent

[UninstallRun]
#ifdef HaveShell
Filename: "{sys}\WindowsPowerShell\v1.0\powershell.exe"; Parameters: "-NoLogo -NoProfile -ExecutionPolicy Bypass -File ""{app}\Shell\ShellMenu.ps1"" -Mode Remove -Quiet"; StatusMsg: "Removing the Windows 11 menu..."; Flags: runhidden waituntilterminated; RunOnceId: "RemoveTinyShellMenu"
#endif
Filename: "{sys}\WindowsPowerShell\v1.0\powershell.exe"; Parameters: "-NoLogo -NoProfile -ExecutionPolicy Bypass -File ""{app}\RemoveModernContextMenu.ps1"""; StatusMsg: "Removing obsolete Windows 11 menu registration..."; Flags: runhidden waituntilterminated; RunOnceId: "RemoveTinyModernMenu"

#ifdef HaveShell
[Code]
const
  DotNetUrl = 'https://builds.dotnet.microsoft.com/dotnet/Sdk/8.0.428/dotnet-sdk-8.0.428-win-x64.exe';

var
  DotNetButton: TNewButton;
  OverrideButton: TNewButton;
  DotNetStatus: TNewStaticText;
  DotNetFound: Boolean;      // a .NET 8 or newer runtime was found
  DotNetVersions: String;    // what was found, for the message
  Win11Blocked: Boolean;     // the Windows 11 menu option is turned off because no .NET runtime was found

// True if <Root>\shared\Microsoft.NETCore.App contains a runtime folder of version 8 or newer.
function HasRuntimeFolder(Root: String): Boolean;
var
  FindRec: TFindRec;
  Dir: String;
begin
  Result := False;
  if Root = '' then Exit;
  Dir := AddBackslash(Root) + 'shared\Microsoft.NETCore.App\';
  if not DirExists(Dir) then Exit;
  if FindFirst(Dir + '*', FindRec) then
  try
    repeat
      if (FindRec.Attributes and FILE_ATTRIBUTE_DIRECTORY) <> 0 then
        if StrToIntDef(Copy(FindRec.Name, 1, Pos('.', FindRec.Name) - 1), 0) >= 8 then
        begin
          Result := True;
          Exit;
        end;
    until not FindNext(FindRec);
  finally
    FindClose(FindRec);
  end;
end;

// A second opinion that does not need PowerShell: 64-bit registry, DOTNET_ROOT and the Program Files folders.
function DotNet8InstalledQuick: Boolean;
var
  Names: TArrayOfString;
  I: Integer;
begin
  Result := False;
  if RegGetValueNames(HKLM64, 'SOFTWARE\dotnet\Setup\InstalledVersions\x64\sharedfx\Microsoft.NETCore.App', Names) then
    for I := 0 to GetArrayLength(Names) - 1 do
      if StrToIntDef(Copy(Names[I], 1, Pos('.', Names[I]) - 1), 0) >= 8 then
      begin
        Result := True;
        Exit;
      end;
  if HasRuntimeFolder(GetEnv('DOTNET_ROOT')) then Result := True
  else if HasRuntimeFolder(GetEnv('ProgramW6432') + '\dotnet') then Result := True
  else if HasRuntimeFolder('C:\Program Files\dotnet') then Result := True;
end;

// Runs the very same detection the install step uses (ShellMenu.ps1 -Mode Detect), so setup and install always agree.
procedure DetectDotNet;
var
  ResultCode: Integer;
  OutFile: String;
  Lines: TArrayOfString;
begin
  DotNetFound := False;
  DotNetVersions := '';
  try
    ExtractTemporaryFile('ShellMenu.ps1');
    OutFile := ExpandConstant('{tmp}\dotnet-check.txt');
    DeleteFile(OutFile);
    if Exec(ExpandConstant('{sys}\WindowsPowerShell\v1.0\powershell.exe'),
        '-NoLogo -NoProfile -ExecutionPolicy Bypass -File "' + ExpandConstant('{tmp}\ShellMenu.ps1') +
        '" -Mode Detect -Quiet -OutFile "' + OutFile + '"', '', SW_HIDE, ewWaitUntilTerminated, ResultCode) then
      if LoadStringsFromFile(OutFile, Lines) and (GetArrayLength(Lines) >= 1) then
      begin
        DotNetFound := Trim(Lines[0]) = 'YES';
        if GetArrayLength(Lines) >= 2 then DotNetVersions := Trim(Lines[1]);
      end;
  except
  end;
  if not DotNetFound then DotNetFound := DotNet8InstalledQuick;
end;

function FindWin11Task: Integer;
var
  I: Integer;
begin
  Result := -1;
  for I := 0 to WizardForm.TasksList.Items.Count - 1 do
    if Pos('Windows 11 right-click menu', WizardForm.TasksList.ItemCaption[I]) > 0 then
    begin
      Result := I;
      Exit;
    end;
end;

// Turns the Windows 11 menu checkbox off and greys it out while no .NET runtime was found.
procedure ApplyWin11TaskState;
var
  I: Integer;
begin
  I := FindWin11Task;
  if I < 0 then Exit;
  if Win11Blocked then
  begin
    WizardForm.TasksList.Checked[I] := False;
    WizardForm.TasksList.ItemEnabled[I] := False;
  end
  else
    WizardForm.TasksList.ItemEnabled[I] := True;
end;

procedure CurPageChanged(CurPageID: Integer);
begin
  if CurPageID = wpSelectTasks then ApplyWin11TaskState;
end;

function InstallWin11Interactive: Boolean;
begin
  Result := (not WizardSilent) and (not Win11Blocked);
end;

function InstallWin11Silent: Boolean;
begin
  Result := WizardSilent and (not Win11Blocked);
end;

procedure DotNetButtonClick(Sender: TObject);
var
  ErrorCode: Integer;
begin
  if not ShellExec('open', DotNetUrl, '', '', SW_SHOWNORMAL, ewNoWait, ErrorCode) then
    MsgBox('Open this address in your browser:' + #13#10 + DotNetUrl, mbInformation, MB_OK);
end;

// For the rare case where .NET is installed but could not be found.
procedure OverrideButtonClick(Sender: TObject);
var
  I: Integer;
begin
  Win11Blocked := False;
  OverrideButton.Visible := False;
  DotNetStatus.Caption := 'Windows 11 menu turned on at your request. It works once .NET 8 is installed.';
  I := FindWin11Task;
  if I >= 0 then
  begin
    WizardForm.TasksList.ItemEnabled[I] := True;
    WizardForm.TasksList.Checked[I] := True;
  end;
end;

procedure InitializeWizard;
var
  V: TWindowsVersion;
begin
  GetWindowsVersionEx(V);
  Win11Blocked := False;
  if V.Build < 22000 then Exit;   // the Windows 11 menu only exists on Windows 11

  DetectDotNet;
  Win11Blocked := not DotNetFound;

  WizardForm.TasksList.Height := WizardForm.TasksList.Height - ScaleY(70);

  DotNetButton := TNewButton.Create(WizardForm);
  DotNetButton.Parent := WizardForm.SelectTasksPage;
  DotNetButton.Left := WizardForm.TasksList.Left;
  DotNetButton.Top := WizardForm.TasksList.Top + WizardForm.TasksList.Height + ScaleY(8);
  DotNetButton.Width := ScaleX(150);
  DotNetButton.Height := ScaleY(26);
  DotNetButton.Caption := 'Download .NET 8...';
  DotNetButton.OnClick := @DotNetButtonClick;

  OverrideButton := TNewButton.Create(WizardForm);
  OverrideButton.Parent := WizardForm.SelectTasksPage;
  OverrideButton.Left := DotNetButton.Left + DotNetButton.Width + ScaleX(8);
  OverrideButton.Top := DotNetButton.Top;
  OverrideButton.Width := ScaleX(190);
  OverrideButton.Height := ScaleY(26);
  OverrideButton.Caption := 'I have .NET 8: turn it on';
  OverrideButton.OnClick := @OverrideButtonClick;
  OverrideButton.Visible := Win11Blocked;

  DotNetStatus := TNewStaticText.Create(WizardForm);
  DotNetStatus.Parent := WizardForm.SelectTasksPage;
  DotNetStatus.Left := WizardForm.TasksList.Left;
  DotNetStatus.Top := DotNetButton.Top + ScaleY(32);
  DotNetStatus.Width := WizardForm.TasksList.Width;
  DotNetStatus.AutoSize := False;
  DotNetStatus.WordWrap := True;
  DotNetStatus.Height := ScaleY(32);
  if DotNetFound then
    DotNetStatus.Caption := '.NET 8 or newer was found (' + DotNetVersions + ').'
  else
    DotNetStatus.Caption := '.NET 8 was not found, so the Windows 11 menu option is turned off. Install .NET 8, then run setup again.';
end;

// Before files are replaced during an update, unregister the old menu package so Explorer lets go of the old handler.
function PrepareToInstall(var NeedsRestart: Boolean): String;
var
  ResultCode: Integer;
begin
  Result := '';
  // Self-contained command (an older installed ShellMenu.ps1 may not know the newer modes).
  Exec(ExpandConstant('{sys}\WindowsPowerShell\v1.0\powershell.exe'),
    '-NoLogo -NoProfile -ExecutionPolicy Bypass -Command "Get-AppxPackage -Name Tiny.ShellMenu -ErrorAction SilentlyContinue | Remove-AppxPackage -ErrorAction SilentlyContinue"',
    '', SW_HIDE, ewWaitUntilTerminated, ResultCode);
end;
#endif

[UninstallDelete]
Type: filesandordirs; Name: "{localappdata}\Temp\Tiny"
Type: filesandordirs; Name: "{localappdata}\Tiny"
; Remove any files left in the selected install folder, including from older installs.
Type: filesandordirs; Name: "{app}"
Type: files; Name: "{autoprograms}\Tiny.lnk"
Type: files; Name: "{autodesktop}\Tiny.lnk"
