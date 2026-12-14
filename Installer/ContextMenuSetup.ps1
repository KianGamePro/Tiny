param(
    [Parameter(Mandatory = $true)]
    [ValidateSet('Install', 'Remove', 'Trust', 'RemoveTrust')]
    [string]$Mode,
    [string]$CompressPackagePath,
    [string]$RestorePackagePath,
    [Parameter(Mandatory = $true)]
    [string]$CertificatePath,
    [string]$ExternalLocation
)

$ErrorActionPreference = 'Stop'
$packageNames = @('Tiny.ContextMenu', 'Tiny.ContextMenu.Compress', 'Tiny.ContextMenu.Restore')
$certStoreName = [System.Security.Cryptography.X509Certificates.StoreName]::TrustedPeople
$staleMenuKeys = @(
    'Software\Classes\*\shell\Tiny',
    'Software\Classes\SystemFileAssociations\.tiny\shell\Tiny',
    'Software\Classes\Tiny.File\shell\Tiny',
    'Software\Classes\Tiny.File\shell\restoreOriginal',
    'Software\Classes\Tiny.File\shell\restore',
    'Software\Classes\.tiny\shell\restoreOriginal',
    'Software\Classes\.tiny\shell\restore',
    'Software\Classes\SystemFileAssociations\.tiny\shell\restore',
    'Software\Classes\SystemFileAssociations\.tiny\shell\extract',
    'Software\Classes\*\shell\restoreOriginal',
    'Software\Classes\*\shell\TinyModernMenu',
    'Software\Classes\Tiny.File\shell\TinyModernMenu',
    'Software\Microsoft\Windows\CurrentVersion\Explorer\CommandStore\shell\TinyModernCompress',
    'Software\Microsoft\Windows\CurrentVersion\Explorer\CommandStore\shell\TinyModernExtract'
)

function Remove-StaleMenuKeys {
    foreach ($hive in @([Microsoft.Win32.RegistryHive]::CurrentUser, [Microsoft.Win32.RegistryHive]::LocalMachine)) {
        $base = [Microsoft.Win32.RegistryKey]::OpenBaseKey($hive, [Microsoft.Win32.RegistryView]::Registry64)
        try {
            foreach ($key in $staleMenuKeys) {
                try { $base.DeleteSubKeyTree($key, $false) } catch [System.UnauthorizedAccessException] { }
            }
        } finally { $base.Dispose() }
    }
}

function Invoke-ElevatedCertificateTask([string]$TaskMode) {
    $powershellExe = Join-Path $PSHOME 'powershell.exe'
    $arguments = '-NoLogo -NoProfile -ExecutionPolicy Bypass -File "' + $PSCommandPath + '" -Mode ' + $TaskMode + ' -CertificatePath "' + $CertificatePath + '"'
    $child = Start-Process -FilePath $powershellExe -Verb RunAs -ArgumentList $arguments -Wait -PassThru
    if ($child.ExitCode -ne 0) { throw "Certificate trust operation failed (exit code $($child.ExitCode))." }
}

if ($Mode -eq 'Trust') {
    $cert = [System.Security.Cryptography.X509Certificates.X509Certificate2]::new($CertificatePath)
    $store = [System.Security.Cryptography.X509Certificates.X509Store]::new(
        $certStoreName, [System.Security.Cryptography.X509Certificates.StoreLocation]::LocalMachine)
    $store.Open([System.Security.Cryptography.X509Certificates.OpenFlags]::ReadWrite)
    if (-not ($store.Certificates | Where-Object Thumbprint -eq $cert.Thumbprint)) { $store.Add($cert) }
    $store.Close()
    exit 0
}

if ($Mode -eq 'RemoveTrust') {
    Remove-StaleMenuKeys
    if (Test-Path -LiteralPath $CertificatePath) {
        $cert = [System.Security.Cryptography.X509Certificates.X509Certificate2]::new($CertificatePath)
        $store = [System.Security.Cryptography.X509Certificates.X509Store]::new(
            $certStoreName, [System.Security.Cryptography.X509Certificates.StoreLocation]::LocalMachine)
        $store.Open([System.Security.Cryptography.X509Certificates.OpenFlags]::ReadWrite)
        foreach ($storedCert in @($store.Certificates | Where-Object Thumbprint -eq $cert.Thumbprint)) { $store.Remove($storedCert) }
        $store.Close()
    }
    exit 0
}

if ($Mode -eq 'Install') {
    try {
        Remove-StaleMenuKeys
        $cert = [System.Security.Cryptography.X509Certificates.X509Certificate2]::new($CertificatePath)
        Invoke-ElevatedCertificateTask 'Trust'
        foreach ($name in $packageNames) {
            Get-AppxPackage -Name $name -ErrorAction SilentlyContinue | Remove-AppxPackage
        }
        Add-AppxPackage -Path $CompressPackagePath -ExternalLocation $ExternalLocation -ForceUpdateFromAnyVersion
        Add-AppxPackage -Path $RestorePackagePath -ExternalLocation $ExternalLocation -ForceUpdateFromAnyVersion
    }
    catch {
        $logDir = Join-Path $env:LOCALAPPDATA 'Tiny'
        New-Item -ItemType Directory -Force $logDir | Out-Null
        $details = "Context menu registration failed: $($_.Exception.Message)`r`n$($_ | Out-String)"
        Set-Content -Path (Join-Path $logDir 'context-menu-setup.log') -Value $details
        Add-Type -AssemblyName System.Windows.Forms
        [System.Windows.Forms.MessageBox]::Show(
            "Tiny could not register its Windows 11 right-click commands.`r`n`r`n$($_.Exception.Message)`r`n`r`nDetails saved to $logDir\context-menu-setup.log",
            'Tiny context menu setup', 'OK', 'Warning') | Out-Null
        exit 1
    }
    exit 0
}

Remove-StaleMenuKeys
foreach ($name in $packageNames) {
    $installed = Get-AppxPackage -Name $name -ErrorAction SilentlyContinue
    if ($installed) { Remove-AppxPackage -Package $installed.PackageFullName }
}

if (Test-Path -LiteralPath $CertificatePath) {
    $cert = [System.Security.Cryptography.X509Certificates.X509Certificate2]::new($CertificatePath)
Invoke-ElevatedCertificateTask 'RemoveTrust'

    # Remove the per-user entry left by earlier setup builds as well.
    $userStore = [System.Security.Cryptography.X509Certificates.X509Store]::new(
        $certStoreName,
        [System.Security.Cryptography.X509Certificates.StoreLocation]::CurrentUser)
    $userStore.Open([System.Security.Cryptography.X509Certificates.OpenFlags]::ReadWrite)
    foreach ($storedCert in @($userStore.Certificates | Where-Object Thumbprint -eq $cert.Thumbprint)) {
        $userStore.Remove($storedCert)
    }
    $userStore.Close()
}
