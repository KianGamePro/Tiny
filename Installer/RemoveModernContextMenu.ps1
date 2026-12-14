param(
    [switch]$MachineCleanup,
    [string]$Thumbprint
)

$ErrorActionPreference = 'Stop'
$packageNames = @('Tiny.ContextMenu', 'Tiny.ContextMenu.Compress', 'Tiny.ContextMenu.Restore')
$certStoreName = [System.Security.Cryptography.X509Certificates.StoreName]::TrustedPeople
$legacyMenuKeys = @(
    'Software\Classes\*\shell\TinyModernMenu',
    'Software\Classes\Tiny.File\shell\TinyModernMenu',
    'Software\Microsoft\Windows\CurrentVersion\Explorer\CommandStore\shell\TinyModernCompress',
    'Software\Microsoft\Windows\CurrentVersion\Explorer\CommandStore\shell\TinyModernExtract'
)

function Remove-StaleMachineKeys {
    $base = [Microsoft.Win32.RegistryKey]::OpenBaseKey(
        [Microsoft.Win32.RegistryHive]::LocalMachine,
        [Microsoft.Win32.RegistryView]::Registry64)
    try {
        foreach ($key in $legacyMenuKeys) { $base.DeleteSubKeyTree($key, $false) }
    } finally { $base.Dispose() }
}

function Remove-Certificate([System.Security.Cryptography.X509Certificates.StoreLocation]$Location) {
    if ([string]::IsNullOrWhiteSpace($Thumbprint)) { return }
    $store = [System.Security.Cryptography.X509Certificates.X509Store]::new($certStoreName, $Location)
    $store.Open([System.Security.Cryptography.X509Certificates.OpenFlags]::ReadWrite)
    try {
        foreach ($cert in @($store.Certificates | Where-Object Thumbprint -eq $Thumbprint)) { $store.Remove($cert) }
    } finally { $store.Close() }
}

if ($MachineCleanup) {
    Remove-StaleMachineKeys
    Remove-Certificate ([System.Security.Cryptography.X509Certificates.StoreLocation]::LocalMachine)
    exit 0
}

foreach ($name in $packageNames) {
    Get-AppxPackage -Name $name -ErrorAction SilentlyContinue | Remove-AppxPackage -ErrorAction SilentlyContinue
}

$base = [Microsoft.Win32.RegistryKey]::OpenBaseKey(
    [Microsoft.Win32.RegistryHive]::CurrentUser,
    [Microsoft.Win32.RegistryView]::Registry64)
try {
    foreach ($key in $legacyMenuKeys) { $base.DeleteSubKeyTree($key, $false) }
} finally { $base.Dispose() }

$thumbprintPath = Join-Path $env:LOCALAPPDATA 'Tiny\ContextMenuSigningThumbprint.txt'
if ([string]::IsNullOrWhiteSpace($Thumbprint) -and (Test-Path -LiteralPath $thumbprintPath)) {
    $Thumbprint = (Get-Content -LiteralPath $thumbprintPath -Raw).Trim()
}
if ([string]::IsNullOrWhiteSpace($Thumbprint)) { exit 0 }

Remove-Certificate ([System.Security.Cryptography.X509Certificates.StoreLocation]::CurrentUser)
$machineStore = [System.Security.Cryptography.X509Certificates.X509Store]::new(
    $certStoreName, [System.Security.Cryptography.X509Certificates.StoreLocation]::LocalMachine)
$machineStore.Open([System.Security.Cryptography.X509Certificates.OpenFlags]::ReadOnly)
$machineHasCertificate = [bool]($machineStore.Certificates | Where-Object Thumbprint -eq $Thumbprint)
$machineStore.Close()

$base = [Microsoft.Win32.RegistryKey]::OpenBaseKey(
    [Microsoft.Win32.RegistryHive]::LocalMachine,
    [Microsoft.Win32.RegistryView]::Registry64)
try {
    foreach ($key in $legacyMenuKeys) {
        $subkey = $base.OpenSubKey($key)
        if ($subkey) { $subkey.Dispose(); $machineHasCertificate = $true }
    }
} finally { $base.Dispose() }

if ($machineHasCertificate) {
    $powershellExe = Join-Path $PSHOME 'powershell.exe'
    $arguments = '-NoLogo -NoProfile -ExecutionPolicy Bypass -File "' + $PSCommandPath + '" -MachineCleanup -Thumbprint ' + $Thumbprint
    $child = Start-Process -FilePath $powershellExe -Verb RunAs -ArgumentList $arguments -Wait -PassThru
    if ($child.ExitCode -ne 0) { throw "Windows 11 menu cleanup failed (exit code $($child.ExitCode))." }
}

if (Test-Path -LiteralPath $thumbprintPath) { Remove-Item -LiteralPath $thumbprintPath -Force }
