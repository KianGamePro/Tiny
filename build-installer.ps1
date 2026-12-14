# Works from any PowerShell (including the VS Code terminal).
# Needs: .NET 8+ SDK (or Visual Studio) and Inno Setup 7.
$ErrorActionPreference = 'Stop'
Set-Location $PSScriptRoot
$versionFromProject = [regex]::Match((Get-Content "$PSScriptRoot\Tiny.csproj" -Raw), '<Version>([^<]+)</Version>').Groups[1].Value
$appVersion = if ($env:TINY_VERSION) { $env:TINY_VERSION.TrimStart('v', 'V') } else { $versionFromProject }
if (-not [regex]::IsMatch($appVersion, '^\d+\.\d+\.\d+$')) { throw "Invalid release version '$appVersion'. Use major.minor.patch." }
# Keep the package identity monotonic even when the displayed app/setup version is reset.
$packageVersion = '1.0.0.0'
$pub = Join-Path $PSScriptRoot 'publish'
if (Test-Path $pub) { Remove-Item $pub -Recurse -Force }

# 1) Find Visual Studio's MSBuild if Visual Studio is installed
$msbuild = $null
$vswhere = "${env:ProgramFiles(x86)}\Microsoft Visual Studio\Installer\vswhere.exe"
if (Test-Path $vswhere) {
    $msbuild = & $vswhere -latest -prerelease -requires Microsoft.Component.MSBuild -find "MSBuild\**\Bin\MSBuild.exe" | Select-Object -First 1
}

# 2) Publish the app
if ($msbuild) {
    Write-Host "Using Visual Studio MSBuild: $msbuild"
    & $msbuild "$PSScriptRoot\Tiny.csproj" /restore /t:Publish /p:Configuration=Release /p:Platform=x64 /p:RuntimeIdentifier=win-x64 "/p:Version=$appVersion" "/p:PublishDir=$pub\"
} else {
    Write-Host "Visual Studio not found, using the dotnet SDK instead."
    dotnet publish "$PSScriptRoot\Tiny.csproj" -c Release -r win-x64 -p:Platform=x64 "/p:Version=$appVersion" -o $pub
}
if ($LASTEXITCODE -ne 0) {
    throw "Build failed (see the first error above). If it mentions Microsoft.Build.Packaging.Pri.Tasks, install Visual Studio Community with the '.NET desktop development' workload and run this again."
}

# 3) Build the IExplorerCommand COM host used by Windows 11's compact context menu.
& dotnet build "$PSScriptRoot\TinyShellExtension\TinyShellExtension.csproj" -c Release
if ($LASTEXITCODE -ne 0) { throw "Tiny shell extension build failed." }
$shellOut = Join-Path $PSScriptRoot 'TinyShellExtension\bin\Release\net8.0-windows10.0.19041.0'
foreach ($shellFile in @(
    'TinyShellExtension.dll',
    'TinyShellExtension.deps.json',
    'TinyShellExtension.runtimeconfig.json',
    'TinyShellExtension.comhost.dll'
)) {
    $source = Join-Path $shellOut $shellFile
    if (-not (Test-Path $source)) { throw "Expected shell extension output is missing: $source" }
    Copy-Item $source -Destination $pub -Force
}

# 4) Pack and sign a sparse identity package. Windows requires package identity
# for IExplorerCommand entries to appear in the Windows 11 compact menu.
$sdkBuildTools = Get-ChildItem (Join-Path $env:USERPROFILE '.nuget\packages\microsoft.windows.sdk.buildtools') -Directory |
    Sort-Object Name -Descending | Select-Object -First 1
if (-not $sdkBuildTools) { throw "Windows SDK Build Tools package not found. Restore Tiny.csproj first." }
$sdkBin = Get-ChildItem (Join-Path $sdkBuildTools.FullName 'bin') -Directory | Sort-Object Name -Descending | Select-Object -First 1
$makeAppx = Join-Path $sdkBin.FullName 'x64\makeappx.exe'
$signTool = Join-Path $sdkBin.FullName 'x64\signtool.exe'
if (-not (Test-Path $makeAppx) -or -not (Test-Path $signTool)) { throw "MakeAppx or SignTool was not found in the Windows SDK Build Tools package." }

$outputDir = Join-Path $PSScriptRoot 'Installer\Output'
New-Item -ItemType Directory -Force $outputDir | Out-Null
$contentDir = Join-Path $PSScriptRoot 'obj\TinyContextMenuSparse'
if (Test-Path $contentDir) { Remove-Item $contentDir -Recurse -Force }
New-Item -ItemType Directory -Force (Join-Path $contentDir 'Assets') | Out-Null
Copy-Item "$PSScriptRoot\Assets\Logo.png" (Join-Path $contentDir 'Assets\Logo.png') -Force
foreach ($menuCommand in @('Compress', 'Restore')) {
    $manifestPath = Join-Path $contentDir 'AppxManifest.xml'
    Copy-Item "$PSScriptRoot\Installer\SparsePackage\AppxManifest.$menuCommand.xml" $manifestPath -Force
    $manifestText = Get-Content $manifestPath -Raw
    $manifestText = [regex]::Replace($manifestText, '(?<=Version=")[^"]+(?=" ProcessorArchitecture)', $packageVersion, 1)
    Set-Content -Path $manifestPath -Value $manifestText -Encoding UTF8
    $sparsePackage = Join-Path $outputDir "TinyContextMenu$menuCommand.msix"
    if (Test-Path $sparsePackage) { Remove-Item $sparsePackage -Force }
    & $makeAppx pack /d $contentDir /p $sparsePackage /nv
    if ($LASTEXITCODE -ne 0) { throw "Sparse $menuCommand package creation failed." }
}

# A local self-signed code-signing certificate supports this personal installer.
# Its public certificate is imported into CurrentUser\TrustedPeople at install time.
$certThumbPath = Join-Path $env:LOCALAPPDATA 'Tiny\ContextMenuSigningThumbprint.txt'
$certThumb = if (Test-Path $certThumbPath) { (Get-Content $certThumbPath -Raw).Trim() } else { $null }
$myStore = [System.Security.Cryptography.X509Certificates.X509Store]::new(
    [System.Security.Cryptography.X509Certificates.StoreName]::My,
    [System.Security.Cryptography.X509Certificates.StoreLocation]::CurrentUser)
$myStore.Open([System.Security.Cryptography.X509Certificates.OpenFlags]::ReadOnly)
$signingCert = if ($certThumb) { $myStore.Certificates | Where-Object Thumbprint -eq $certThumb | Select-Object -First 1 } else { $null }
$myStore.Close()
if (-not $signingCert -or -not $signingCert.HasPrivateKey) {
    $rsa = [System.Security.Cryptography.RSA]::Create(2048)
    $request = [System.Security.Cryptography.X509Certificates.CertificateRequest]::new(
        'CN=Tiny Context Menu', $rsa,
        [System.Security.Cryptography.HashAlgorithmName]::SHA256,
        [System.Security.Cryptography.RSASignaturePadding]::Pkcs1)
    $request.CertificateExtensions.Add([System.Security.Cryptography.X509Certificates.X509BasicConstraintsExtension]::new($false, $false, 0, $true))
    $request.CertificateExtensions.Add([System.Security.Cryptography.X509Certificates.X509KeyUsageExtension]::new(
        [System.Security.Cryptography.X509Certificates.X509KeyUsageFlags]::DigitalSignature, $true))
    $eku = [System.Security.Cryptography.OidCollection]::new()
    $eku.Add([System.Security.Cryptography.Oid]::new('1.3.6.1.5.5.7.3.3')) | Out-Null
    $request.CertificateExtensions.Add([System.Security.Cryptography.X509Certificates.X509EnhancedKeyUsageExtension]::new($eku, $false))
    $signingCert = $request.CreateSelfSigned([DateTimeOffset]::UtcNow.AddMinutes(-5), [DateTimeOffset]::UtcNow.AddYears(10))
    $myStore = [System.Security.Cryptography.X509Certificates.X509Store]::new(
        [System.Security.Cryptography.X509Certificates.StoreName]::My,
        [System.Security.Cryptography.X509Certificates.StoreLocation]::CurrentUser)
    $myStore.Open([System.Security.Cryptography.X509Certificates.OpenFlags]::ReadWrite)
    $myStore.Add($signingCert)
    $myStore.Close()
    $certFolder = Split-Path $certThumbPath -Parent
    New-Item -ItemType Directory -Force $certFolder | Out-Null
    $certThumb = $signingCert.Thumbprint
    Set-Content -Path $certThumbPath -Value $certThumb -NoNewline
}
$publicCert = Join-Path $outputDir 'TinyContextMenu.cer'
 [IO.File]::WriteAllBytes($publicCert, $signingCert.Export([System.Security.Cryptography.X509Certificates.X509ContentType]::Cert))
$pfxPath = Join-Path $contentDir 'SigningCertificate.pfx'
$pfxPassword = 'TinyContextMenuBuildOnly'
[IO.File]::WriteAllBytes($pfxPath, $signingCert.Export([System.Security.Cryptography.X509Certificates.X509ContentType]::Pfx, $pfxPassword))
foreach ($menuCommand in @('Compress', 'Restore')) {
    $sparsePackage = Join-Path $outputDir "TinyContextMenu$menuCommand.msix"
    & $signTool sign /fd SHA256 /f $pfxPath /p $pfxPassword $sparsePackage
    if ($LASTEXITCODE -ne 0) { throw "Sparse $menuCommand package signing failed." }
}
Remove-Item $pfxPath -Force

# 5) Build the installer (Inno Setup 7 preferred, 6 still works)
$candidates = @(
    "$env:ProgramFiles\Inno Setup 7\ISCC.exe",
    "${env:ProgramFiles(x86)}\Inno Setup 7\ISCC.exe",
    "$env:LOCALAPPDATA\Programs\Inno Setup 7\ISCC.exe",
    "${env:ProgramFiles(x86)}\Inno Setup 6\ISCC.exe",
    "$env:LOCALAPPDATA\Programs\Inno Setup 6\ISCC.exe"
)
$iscc = $candidates | Where-Object { Test-Path $_ } | Select-Object -First 1
if (-not $iscc) { throw "Install Inno Setup 7 first: https://jrsoftware.org/isdl.php  (or: winget install --id JRSoftware.InnoSetup.7 -e -s winget)" }
Write-Host "Using Inno Setup: $iscc"
& $iscc "/DPublishDir=$pub" "/DAppVersion=$appVersion" "$PSScriptRoot\Installer\Tiny.iss"
if ($LASTEXITCODE -ne 0) { throw "Installer build failed." }

Write-Host "`nDone: $PSScriptRoot\Installer\Output\TinySetup.exe"
