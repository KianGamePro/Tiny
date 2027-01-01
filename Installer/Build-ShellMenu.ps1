# Builds Tiny's Windows 11 menu add-on into <PublishDir>\Shell:
#   TinyShell.* (COM handler), Tiny.msix (signed sparse package), Tiny.cer (public certificate), ShellMenu.ps1
# Called by build-installer.ps1. If anything here fails, the installer is still built without the Windows 11 menu.
param(
    [Parameter(Mandatory)][string]$PublishDir,
    [Parameter(Mandatory)][string]$Version        # major.minor.patch
)
$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $PSScriptRoot
$shellOut = Join-Path $PublishDir 'Shell'
$staging = Join-Path $root 'obj\ShellMenuPackage'
$subject = 'CN=Tiny Shell Menu'    # must match Publisher in Installer\ShellMenu\AppxManifest.xml

# 1) COM handler
dotnet publish (Join-Path $root 'TinyShell\TinyShell.csproj') -c Release -o $shellOut
if ($LASTEXITCODE -ne 0) { throw 'TinyShell build failed.' }
if (-not (Test-Path -LiteralPath (Join-Path $shellOut 'TinyShell.comhost.dll'))) { throw 'TinyShell.comhost.dll was not produced.' }

# 2) MakeAppx / SignTool (shipped in the Microsoft.Windows.SDK.BuildTools NuGet package that Tiny already uses)
$searchRoots = @()
$nugetRoot = if ($env:NUGET_PACKAGES) { $env:NUGET_PACKAGES } else { Join-Path $env:USERPROFILE '.nuget\packages' }
$searchRoots += Join-Path $nugetRoot 'microsoft.windows.sdk.buildtools'
$searchRoots += "${env:ProgramFiles(x86)}\Windows Kits\10\bin"
$makeappx = $searchRoots | Where-Object { Test-Path -LiteralPath $_ } | ForEach-Object {
        Get-ChildItem -LiteralPath $_ -Recurse -Filter makeappx.exe -ErrorAction SilentlyContinue
    } | Where-Object { $_.FullName -match '\\x64\\' } | Sort-Object FullName -Descending | Select-Object -First 1
if (-not $makeappx) { throw 'makeappx.exe was not found (restore the Tiny project first, or install the Windows SDK).' }
$signtool = Join-Path $makeappx.DirectoryName 'signtool.exe'
if (-not (Test-Path -LiteralPath $signtool)) { throw "signtool.exe was not found next to $($makeappx.FullName)." }

# 3) Package contents
if (Test-Path -LiteralPath $staging) { Remove-Item -LiteralPath $staging -Recurse -Force }
New-Item -ItemType Directory -Path "$staging\Assets" -Force | Out-Null
Copy-Item (Join-Path $PSScriptRoot 'ShellMenu\Assets\*') "$staging\Assets"
$manifest = Get-Content -LiteralPath (Join-Path $PSScriptRoot 'ShellMenu\AppxManifest.xml') -Raw
$manifest = $manifest -replace 'Version="0\.0\.0\.0"', "Version=`"$Version.0`""
Set-Content -LiteralPath "$staging\AppxManifest.xml" -Value $manifest -Encoding UTF8

# 4) Signing certificate.
#    Default: a fresh one-off certificate per build. Its private key only exists in memory and in a temporary file that
#    is deleted right after signing, so nobody can reuse it to sign anything else. Only the public .cer ships.
#    To keep one certificate across releases (so updates don't need administrator permission again), set
#    TINY_SHELL_PFX (path) and TINY_SHELL_PFX_PASSWORD; its subject must be exactly "$subject".
$pfxPassword = [Guid]::NewGuid().ToString('N')
$pfx = Join-Path $staging 'sign.pfx'
$X = 'System.Security.Cryptography.X509Certificates'
if ($env:TINY_SHELL_PFX) {
    $cert = New-Object "$X.X509Certificate2" -ArgumentList $env:TINY_SHELL_PFX, $env:TINY_SHELL_PFX_PASSWORD, 'Exportable'
    if ($cert.Subject -ne $subject) { throw "Certificate subject '$($cert.Subject)' must be '$subject'." }
    $pfxPassword = $env:TINY_SHELL_PFX_PASSWORD
    Copy-Item -LiteralPath $env:TINY_SHELL_PFX -Destination $pfx
} else {
    $rsa = [System.Security.Cryptography.RSA]::Create(2048)
    $request = New-Object "$X.CertificateRequest" -ArgumentList $subject, $rsa,
        ([System.Security.Cryptography.HashAlgorithmName]::SHA256), ([System.Security.Cryptography.RSASignaturePadding]::Pkcs1)
    $request.CertificateExtensions.Add((New-Object "$X.X509BasicConstraintsExtension" -ArgumentList $false, $false, 0, $true))
    $request.CertificateExtensions.Add((New-Object "$X.X509KeyUsageExtension" -ArgumentList ([System.Security.Cryptography.X509Certificates.X509KeyUsageFlags]::DigitalSignature), $true))
    $eku = New-Object System.Security.Cryptography.OidCollection
    [void]$eku.Add((New-Object System.Security.Cryptography.Oid -ArgumentList '1.3.6.1.5.5.7.3.3'))   # code signing
    $request.CertificateExtensions.Add((New-Object "$X.X509EnhancedKeyUsageExtension" -ArgumentList $eku, $true))
    $cert = $request.CreateSelfSigned([DateTimeOffset]::UtcNow.AddDays(-1), [DateTimeOffset]::UtcNow.AddYears(5))
    [IO.File]::WriteAllBytes($pfx, $cert.Export([System.Security.Cryptography.X509Certificates.X509ContentType]::Pfx, $pfxPassword))
}

try {
    # 5) Pack and sign. /nv: the package is "sparse", its files live in the install folder, not inside the package.
    $msix = Join-Path $shellOut 'Tiny.msix'
    & $makeappx.FullName pack /d $staging /p $msix /nv /o
    if ($LASTEXITCODE -ne 0) { throw 'makeappx failed.' }
    & $signtool sign /fd SHA256 /f $pfx /p $pfxPassword $msix
    if ($LASTEXITCODE -ne 0) { throw 'signtool failed.' }
}
finally {
    if (Test-Path -LiteralPath $pfx) { Remove-Item -LiteralPath $pfx -Force }
}

# 6) Public certificate + install script
[IO.File]::WriteAllBytes((Join-Path $shellOut 'Tiny.cer'), $cert.Export([System.Security.Cryptography.X509Certificates.X509ContentType]::Cert))
Copy-Item (Join-Path $PSScriptRoot 'ShellMenu.ps1') $shellOut -Force
Copy-Item (Join-Path $PSScriptRoot 'Diagnose-ShellMenu.ps1') $shellOut -Force
Write-Host "Windows 11 menu add-on built: $shellOut"
