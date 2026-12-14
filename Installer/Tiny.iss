; Build with Inno Setup 7 (free): https://jrsoftware.org/isdl.php
; Easiest: run build-installer.ps1 in the project folder.
#define AppName "Tiny"
#ifndef AppVersion
  #define AppVersion "1.0.0"
#endif
#define AppExe "Tiny.exe"
#ifndef PublishDir
  #define PublishDir "..\bin\x64\Release\net8.0-windows10.0.22621.0\win-x64\publish"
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
Name: "contextmenu"; Description: "Add right-click menu entries (Compress to Tiny, Restore original)"; GroupDescription: "Explorer:"
Name: "desktopicon"; Description: "Create a desktop shortcut"; GroupDescription: "Shortcuts:"; Flags: unchecked

[Files]
Source: "{#PublishDir}\*"; DestDir: "{app}"; Flags: ignoreversion recursesubdirs createallsubdirs
Source: "Output\TinyContextMenuCompress.msix"; DestDir: "{tmp}"; Flags: deleteafterinstall; Tasks: contextmenu
Source: "Output\TinyContextMenuRestore.msix"; DestDir: "{tmp}"; Flags: deleteafterinstall; Tasks: contextmenu
Source: "Output\TinyContextMenu.cer"; DestDir: "{app}"; Flags: ignoreversion
Source: "ContextMenuSetup.ps1"; DestDir: "{app}"; Flags: ignoreversion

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
; Remove the older non-working Tiny submenu from existing installs.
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
Filename: "{sys}\WindowsPowerShell\v1.0\powershell.exe"; Parameters: "-NoLogo -NoProfile -ExecutionPolicy Bypass -File ""{app}\ContextMenuSetup.ps1"" -Mode Install -CompressPackagePath ""{tmp}\TinyContextMenuCompress.msix"" -RestorePackagePath ""{tmp}\TinyContextMenuRestore.msix"" -CertificatePath ""{app}\TinyContextMenu.cer"" -ExternalLocation ""{app}"""; Description: "Register Tiny in the Windows 11 context menu"; StatusMsg: "Registering Windows 11 context menu..."; Flags: runhidden waituntilterminated; Tasks: contextmenu
Filename: "{sys}\WindowsPowerShell\v1.0\powershell.exe"; Parameters: "-NoLogo -NoProfile -ExecutionPolicy Bypass -File ""{app}\ContextMenuSetup.ps1"" -Mode Remove -CertificatePath ""{app}\TinyContextMenu.cer"""; StatusMsg: "Removing Tiny context menu registration..."; Flags: runhidden waituntilterminated; Tasks: not contextmenu
Filename: "{app}\{#AppExe}"; Description: "Launch Tiny"; Flags: nowait postinstall skipifsilent

[UninstallRun]
Filename: "{sys}\WindowsPowerShell\v1.0\powershell.exe"; Parameters: "-NoLogo -NoProfile -ExecutionPolicy Bypass -File ""{app}\ContextMenuSetup.ps1"" -Mode Remove -CertificatePath ""{app}\TinyContextMenu.cer"""; StatusMsg: "Removing Tiny from the Windows 11 context menu..."; Flags: runhidden waituntilterminated; RunOnceId: "RemoveTinyContextMenu"

[UninstallDelete]
Type: filesandordirs; Name: "{localappdata}\Temp\Tiny"
Type: filesandordirs; Name: "{localappdata}\Tiny"
; Remove any files left in the selected install folder, including from older installs.
Type: filesandordirs; Name: "{app}"
Type: files; Name: "{autoprograms}\Tiny.lnk"
Type: files; Name: "{autodesktop}\Tiny.lnk"
