# Registers / removes Tiny's Windows 11 compact right-click menu. Run by the installer (and uninstaller).
#   -Mode Install  : trust the package certificate (asks for administrator permission once) and register the package
#   -Mode Remove   : unregister the package and remove its certificate
#   -Mode Unregister : only unregister the package (used before files are replaced during an update)
#   -Mode Detect   : look for a .NET 8+ runtime and write YES/NO and the versions found to -OutFile (used by setup)
#   -Mode CleanMachine : elevated; remove old machine-wide classic Tiny menu entries that would show up twice
# Everything is best effort: if anything fails, Tiny still works and the classic menu is unaffected.
param(
    [ValidateSet('Install', 'Remove', 'Unregister', 'UnregisterAll', 'Detect', 'CleanMachine', 'TrustCert', 'UntrustCert')][string]$Mode = 'Install',
    [string]$AppDir,
    [string]$CertPath,
    [string]$OutFile,
    [switch]$Quiet
)

$ErrorActionPreference = 'Stop'
$PackageName = 'Tiny.ShellMenu'
$CertSubject = 'CN=Tiny Shell Menu'
$LogDir = Join-Path $env:LOCALAPPDATA 'Tiny'
$LogFile = Join-Path $LogDir 'shell-menu-setup.log'
$DotNetUrl = 'https://builds.dotnet.microsoft.com/dotnet/Sdk/8.0.428/dotnet-sdk-8.0.428-win-x64.exe'
$Cs = [System.Security.Cryptography.X509Certificates.StoreName]::TrustedPeople
$Lm = [System.Security.Cryptography.X509Certificates.StoreLocation]::LocalMachine

function Write-Log([string]$Message) {
    try {
        New-Item -ItemType Directory -Force $LogDir | Out-Null
        Add-Content -LiteralPath $LogFile -Value "$(Get-Date -Format s)  [$Mode] $Message"
    } catch { }
}

# The classic (registry) menu entries Tiny's setup writes. Windows 11 shows a package's command in BOTH menus, so when the
# package is registered these must go, or "Show more options" lists Tiny twice. Older versions used other key names.
$ClassicVerbKeys = @(
    'Software\Classes\*\shell\TinyCompress',
    'Software\Classes\SystemFileAssociations\.tiny\shell\restoreOriginal',
    'Software\Classes\Tiny.File\shell\extract',
    'Software\Classes\*\shell\TinyModernMenu',
    'Software\Classes\Tiny.File\shell\TinyModernMenu'
)

function Test-ClassicVerbs([Microsoft.Win32.RegistryKey]$Root) {
    foreach ($k in $ClassicVerbKeys) {
        $key = $Root.OpenSubKey($k)
        if ($key) { $key.Close(); return $true }
    }
    return $false
}

function Remove-ClassicVerbs([Microsoft.Win32.RegistryKey]$Root) {
    foreach ($k in $ClassicVerbKeys) {
        try { $Root.DeleteSubKeyTree($k, $false) } catch { Write-Log "Could not remove $k : $($_.Exception.Message)" }
    }
}

function Open-MachineRegistry { [Microsoft.Win32.RegistryKey]::OpenBaseKey([Microsoft.Win32.RegistryHive]::LocalMachine, [Microsoft.Win32.RegistryView]::Registry64) }

function Show-Note([string]$Message) {
    Write-Log $Message
    if ($Quiet) { return }
    try {
        Add-Type -AssemblyName System.Windows.Forms
        [void][System.Windows.Forms.MessageBox]::Show($Message, 'Tiny', 'OK', 'Information')
    } catch { }
}

function Open-MachineStore([System.Security.Cryptography.X509Certificates.OpenFlags]$Flags) {
    $store = [System.Security.Cryptography.X509Certificates.X509Store]::new($Cs, $Lm)
    $store.Open($Flags)
    return $store
}

function Remove-TinyCertificates {
    $store = Open-MachineStore ([System.Security.Cryptography.X509Certificates.OpenFlags]::ReadWrite)
    try {
        foreach ($c in @($store.Certificates | Where-Object { $_.Subject -eq $CertSubject })) { $store.Remove($c) }
    } finally { $store.Close() }
}

function Test-TinyCertificateTrusted([string]$Thumbprint) {
    $store = Open-MachineStore ([System.Security.Cryptography.X509Certificates.OpenFlags]::ReadOnly)
    try { return [bool]($store.Certificates | Where-Object { $_.Thumbprint -eq $Thumbprint }) }
    finally { $store.Close() }
}

function Invoke-Elevated([string]$ChildArguments) {
    $powershellExe = Join-Path $PSHOME 'powershell.exe'
    $arguments = '-NoLogo -NoProfile -ExecutionPolicy Bypass -File "' + $PSCommandPath + '" ' + $ChildArguments + ' -Quiet'
    $child = Start-Process -FilePath $powershellExe -Verb RunAs -ArgumentList $arguments -Wait -PassThru -WindowStyle Hidden
    return $child.ExitCode
}

# Lists the x64 .NET runtimes it can find. Looks in several places on purpose: a 32-bit PowerShell sees a
# redirected registry, and .NET can also live under DOTNET_ROOT or another Program Files folder.
function Get-DotNetRuntimeVersions {
    $found = New-Object System.Collections.Generic.List[string]

    try {   # 1) 64-bit registry view, regardless of this process's bitness
        $base = [Microsoft.Win32.RegistryKey]::OpenBaseKey([Microsoft.Win32.RegistryHive]::LocalMachine, [Microsoft.Win32.RegistryView]::Registry64)
        $key = $base.OpenSubKey('SOFTWARE\dotnet\Setup\InstalledVersions\x64\sharedfx\Microsoft.NETCore.App')
        if ($key) { foreach ($n in $key.GetValueNames()) { $found.Add($n) }; $key.Close() }
        $base.Close()
    } catch { }

    # 2) shared-runtime folders next to dotnet.exe
    $roots = @()
    if ($env:DOTNET_ROOT) { $roots += $env:DOTNET_ROOT }
    if ($env:ProgramW6432) { $roots += (Join-Path $env:ProgramW6432 'dotnet') }
    $roots += 'C:\Program Files\dotnet'
    foreach ($r in ($roots | Select-Object -Unique)) {
        $dir = Join-Path $r 'shared\Microsoft.NETCore.App'
        if (Test-Path -LiteralPath $dir) {
            foreach ($d in (Get-ChildItem -LiteralPath $dir -Directory -ErrorAction SilentlyContinue)) { $found.Add($d.Name) }
        }
    }

    # 3) whatever "dotnet" is on PATH
    try {
        $dotnet = Get-Command dotnet.exe -ErrorAction SilentlyContinue | Select-Object -First 1
        if ($dotnet) {
            foreach ($line in (& $dotnet.Source --list-runtimes 2>$null)) {
                if ($line -match '^Microsoft\.NETCore\.App (\S+)') { $found.Add($Matches[1]) }
            }
        }
    } catch { }

    return @($found | Select-Object -Unique)
}

function Test-DotNetRuntime([string[]]$Versions) {
    foreach ($v in $Versions) {
        try { if ([version]($v -replace '-.*$', '') -ge [version]'8.0') { return $true } } catch { }
    }
    return $false
}

function Offer-DotNetDownload([string[]]$Versions) {
    $seen = if ($Versions.Count) { $Versions -join ', ' } else { 'none' }
    Write-Log "Could not confirm a .NET 8+ runtime. Found: $seen"
    if ($Quiet) { return }
    try {
        Add-Type -AssemblyName System.Windows.Forms
        $answer = [System.Windows.Forms.MessageBox]::Show(
            ("Tiny's Windows 11 right-click menu needs the .NET 8 runtime (x64) or newer, and setup could not find it.`n`n" +
             "Found: $seen`n`n" +
             "The menu is being set up anyway and will start working as soon as .NET 8 is installed. " +
             "Open the .NET 8 download page now?"),
            'Tiny', 'YesNo', 'Information')
        if ($answer -eq 'Yes') { Start-Process $DotNetUrl }
    } catch { }
}

try {
    switch ($Mode) {
        'TrustCert' {
            Remove-TinyCertificates
            $store = Open-MachineStore ([System.Security.Cryptography.X509Certificates.OpenFlags]::ReadWrite)
            try { $store.Add([System.Security.Cryptography.X509Certificates.X509Certificate2]::new($CertPath)) }
            finally { $store.Close() }
            exit 0
        }
        'UntrustCert' { Remove-TinyCertificates; exit 0 }

        'CleanMachine' {   # elevated
            $machine = Open-MachineRegistry
            try { Remove-ClassicVerbs $machine } finally { $machine.Close() }
            exit 0
        }

        'Detect' {
            $found = Get-DotNetRuntimeVersions
            $ok = Test-DotNetRuntime $found
            Write-Log ('Detect: ' + $(if ($found.Count) { $found -join ', ' } else { 'none' }))
            if ($OutFile) { Set-Content -LiteralPath $OutFile -Value @($(if ($ok) { 'YES' } else { 'NO' }), ($found -join ', ')) -Encoding ASCII }
            exit 0
        }

        'UnregisterAll' {   # elevated: also clears registrations that block a re-install (0x80073CFB)
            Get-AppxPackage -AllUsers -Name $PackageName -ErrorAction SilentlyContinue | Remove-AppxPackage -AllUsers -ErrorAction SilentlyContinue
            exit 0
        }

        'Unregister' {
            Get-AppxPackage -Name $PackageName -ErrorAction SilentlyContinue | Remove-AppxPackage -ErrorAction SilentlyContinue
            exit 0
        }

        'Remove' {
            Get-AppxPackage -Name $PackageName -ErrorAction SilentlyContinue | Remove-AppxPackage -ErrorAction SilentlyContinue
            $store = Open-MachineStore ([System.Security.Cryptography.X509Certificates.OpenFlags]::ReadOnly)
            $present = [bool]($store.Certificates | Where-Object { $_.Subject -eq $CertSubject })
            $store.Close()
            if ($present) { [void](Invoke-Elevated '-Mode UntrustCert') }   // best effort; user may decline
            exit 0
        }

        'Install' {
            if ([Environment]::OSVersion.Version.Build -lt 22000) { Write-Log 'Not Windows 11; skipped.'; exit 0 }
            $shell = Join-Path $AppDir 'Shell'
            $msix = Join-Path $shell 'Tiny.msix'
            $cer = Join-Path $shell 'Tiny.cer'
            if (-not ((Test-Path -LiteralPath $msix) -and (Test-Path -LiteralPath $cer))) { Write-Log 'Package files not found; skipped.'; exit 0 }

            # Detection can be wrong on unusual setups, so a "not found" never blocks the setup; it only warns.
            $runtimes = Get-DotNetRuntimeVersions
            Write-Log ('.NET runtimes found: ' + $(if ($runtimes.Count) { $runtimes -join ', ' } else { 'none' }))
            if (-not (Test-DotNetRuntime $runtimes)) { Offer-DotNetDownload $runtimes }

            $cert = [System.Security.Cryptography.X509Certificates.X509Certificate2]::new($cer)
            if (-not (Test-TinyCertificateTrusted $cert.Thumbprint)) {
                $code = Invoke-Elevated ('-Mode TrustCert -CertPath "' + $cer + '"')
                if ($code -ne 0 -or -not (Test-TinyCertificateTrusted $cert.Thumbprint)) {
                    Show-Note 'The Windows 11 right-click menu was skipped because administrator permission was not granted. You can run Tiny setup again to retry.'
                    exit 0
                }
            }

            # Windows refuses a rebuilt package that has the same version as an installed one (0x80073CFB),
            # so always remove the old registration first.
            Get-AppxPackage -Name $PackageName -ErrorAction SilentlyContinue | Remove-AppxPackage -ErrorAction SilentlyContinue
            try {
                Add-AppxPackage -Path $msix -ExternalLocation $AppDir -ForceUpdateFromAnyVersion
            }
            catch {
                if ($_.Exception.Message -notmatch '0x80073CFB') { throw }
                Write-Log 'An old registration is blocking the new package; clearing it (administrator permission needed).'
                [void](Invoke-Elevated '-Mode UnregisterAll')
                Add-AppxPackage -Path $msix -ExternalLocation $AppDir -ForceUpdateFromAnyVersion
            }
            Write-Log 'Package registered.'

            # Windows 11 lists the package's command in the classic menu as well, so the classic entries would
            # appear a second time. The package is registered, so remove them (per-user ones here; machine-wide
            # leftovers from older installs need administrator permission, which is only asked for if they exist).
            # Only when .NET is there: without it the package's command cannot run, and the classic entries
            # must stay so that there is still a working menu.
            if (Test-DotNetRuntime $runtimes) {
                Remove-ClassicVerbs ([Microsoft.Win32.Registry]::CurrentUser)
                $machine = Open-MachineRegistry
                try { $staleMachine = Test-ClassicVerbs $machine } finally { $machine.Close() }
                if ($staleMachine) { [void](Invoke-Elevated '-Mode CleanMachine') }
                Write-Log 'Removed duplicate classic menu entries.'
            }
            else { Write-Log 'No .NET 8+ runtime found: classic menu entries kept.' }
            exit 0
        }
    }
}
catch {
    Show-Note ("The Windows 11 right-click menu could not be set up (the classic menu still works).`n`n$($_.Exception.Message)`n`nDetails: $LogFile")
    exit 0
}
