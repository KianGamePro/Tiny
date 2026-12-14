# Build Tiny and the legacy-only installer on Windows.
$ErrorActionPreference = 'Stop'
Set-Location $PSScriptRoot

$versionFromProject = [regex]::Match(
    (Get-Content "$PSScriptRoot\Tiny.csproj" -Raw),
    '<Version>([^<]+)</Version>').Groups[1].Value
$appVersion = if ($env:TINY_VERSION) { $env:TINY_VERSION.TrimStart('v', 'V') } else { $versionFromProject }
if (-not [regex]::IsMatch($appVersion, '^\d+\.\d+\.\d+$')) {
    throw "Invalid release version '$appVersion'. Use major.minor.patch."
}

$pub = Join-Path $PSScriptRoot 'publish'
if (Test-Path -LiteralPath $pub) { Remove-Item -LiteralPath $pub -Recurse -Force }

$msbuild = $null
$vswhere = "${env:ProgramFiles(x86)}\Microsoft Visual Studio\Installer\vswhere.exe"
if (Test-Path -LiteralPath $vswhere) {
    $msbuild = & $vswhere -latest -prerelease -requires Microsoft.Component.MSBuild -find 'MSBuild\**\Bin\MSBuild.exe' |
        Select-Object -First 1
}

if ($msbuild) {
    Write-Host "Using Visual Studio MSBuild: $msbuild"
    & $msbuild "$PSScriptRoot\Tiny.csproj" /restore /t:Publish /p:Configuration=Release /p:Platform=x64 /p:RuntimeIdentifier=win-x64 "/p:Version=$appVersion" "/p:PublishDir=$pub\"
} else {
    Write-Host 'Visual Studio not found, using the .NET SDK instead.'
    dotnet publish "$PSScriptRoot\Tiny.csproj" -c Release -r win-x64 -p:Platform=x64 "/p:Version=$appVersion" -o $pub
}
if ($LASTEXITCODE -ne 0) {
    throw "Build failed (see the first error above). If it mentions Microsoft.Build.Packaging.Pri.Tasks, install Visual Studio Community with the '.NET desktop development' workload and run this again."
}

# WinUI's generated XAML pages are emitted beside the build output as loose
# XBF resources, but dotnet publish does not include them in this unpackaged
# desktop app. Without them, the context-menu launch window loads with missing
# named controls and crashes immediately.
$buildOutput = Join-Path $PSScriptRoot 'bin\x64\Release\net8.0-windows10.0.22621.0\win-x64'
$xamlResources = @(Get-ChildItem -LiteralPath $buildOutput -Filter '*.xbf' -File -ErrorAction Stop)
if ($xamlResources.Count -eq 0) {
    throw "No compiled WinUI XAML resources were found in '$buildOutput'."
}
foreach ($resource in $xamlResources) {
    Copy-Item -LiteralPath $resource.FullName -Destination $pub -Force
}
$appResources = Join-Path $buildOutput 'Tiny.pri'
if (-not (Test-Path -LiteralPath $appResources)) {
    throw "The compiled application resource index was not found at '$appResources'."
}
Copy-Item -LiteralPath $appResources -Destination $pub -Force

# Keep image and icon assets beside the unpackaged executable. In particular,
# Logo.png is loaded by the main and file-action windows at runtime.
$sourceAssets = Join-Path $PSScriptRoot 'Assets'
$publishAssets = Join-Path $pub 'Assets'
New-Item -ItemType Directory -Path $publishAssets -Force | Out-Null
Copy-Item -Path (Join-Path $sourceAssets '*') -Destination $publishAssets -Recurse -Force

$outputDir = Join-Path $PSScriptRoot 'Installer\Output'
New-Item -ItemType Directory -Force $outputDir | Out-Null
foreach ($obsoleteArtifact in @(
    'TinyContextMenu.msix', 'TinyContextMenuCompress.msix', 'TinyContextMenuRestore.msix', 'TinyContextMenu.cer',
    'TinySetup-1.0.1-LegacyOnly.exe'
)) {
    $path = Join-Path $outputDir $obsoleteArtifact
    if (Test-Path -LiteralPath $path) { Remove-Item -LiteralPath $path -Force }
}
$oldSparseContents = Join-Path $PSScriptRoot 'obj\TinyContextMenuSparse'
if (Test-Path -LiteralPath $oldSparseContents) { Remove-Item -LiteralPath $oldSparseContents -Recurse -Force }

$candidates = @(
    "$env:ProgramFiles\Inno Setup 7\ISCC.exe",
    "${env:ProgramFiles(x86)}\Inno Setup 7\ISCC.exe",
    "$env:LOCALAPPDATA\Programs\Inno Setup 7\ISCC.exe",
    "${env:ProgramFiles(x86)}\Inno Setup 6\ISCC.exe",
    "$env:LOCALAPPDATA\Programs\Inno Setup 6\ISCC.exe"
)
$iscc = $candidates | Where-Object { Test-Path -LiteralPath $_ } | Select-Object -First 1
if (-not $iscc) {
    throw 'Install Inno Setup 7 first: https://jrsoftware.org/isdl.php (or: winget install --id JRSoftware.InnoSetup.7 -e -s winget)'
}

Write-Host "Using Inno Setup: $iscc"
& $iscc "/DPublishDir=$pub" "/DAppVersion=$appVersion" "$PSScriptRoot\Installer\Tiny.iss"
if ($LASTEXITCODE -ne 0) { throw 'Installer build failed.' }

Write-Host "`nDone: $PSScriptRoot\Installer\Output\TinySetup.exe"
