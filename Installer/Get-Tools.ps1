# Downloads the helper programs Tiny's format v3 uses and puts them in <Destination> (shipped as <app>\Tools):
#   cjxl.exe, djxl.exe   JPEG XL (libjxl, BSD-3-Clause): lossless JPEG repack, PNG
#   flac.exe, libFLAC.dll  FLAC (Xiph.Org; flac.exe is GPL-2.0, libFLAC is BSD-3-Clause): lossless WAV
# Every download is checked against a pinned SHA-256. If a download fails, the build continues without that tool
# and Tiny simply falls back to plain compression for those file types.
param(
    [Parameter(Mandatory)][string]$Destination,
    [string]$CacheDir = (Join-Path (Split-Path -Parent $PSScriptRoot) 'obj\tools-cache')
)
$ErrorActionPreference = 'Stop'

$packages = @(
    @{
        Name   = 'libjxl 0.13.0'
        Url    = 'https://github.com/libjxl/libjxl/releases/download/v0.13.0/jxl-x64-windows-static.zip'
        Sha256 = 'e394519c05ea9e5b83947f89b40afbf1ea7c631a608406c5de945a4c5bdcdcb7'
        Root   = 'x64-windows-static'
        Files  = @('bin/cjxl.exe', 'bin/djxl.exe')
        Licenses = @('licenses/LICENSE.libjxl', 'licenses/LICENSE.brotli', 'licenses/LICENSE.highway',
                     'licenses/LICENSE.libjpeg-turbo', 'licenses/LICENSE.libpng', 'licenses/LICENSE.giflib', 'licenses/LICENSE.libwebp')
    },
    @{
        Name   = 'FLAC 1.5.0'
        Url    = 'https://github.com/xiph/flac/releases/download/1.5.0/flac-1.5.0-win.zip'
        Sha256 = '53f1500f0d6e7c61379d7fee50d4a9f7f504c650009506d9ba015530d76c0dde'
        Root   = 'flac-1.5.0-win'
        Files  = @('Win64/flac.exe', 'Win64/libFLAC.dll')
        Licenses = @('COPYING.GPL', 'COPYING.LGPL', 'COPYING.Xiph')
    }
)

New-Item -ItemType Directory -Force -Path $Destination, $CacheDir | Out-Null
$licenseDir = Join-Path $Destination 'licenses'
New-Item -ItemType Directory -Force -Path $licenseDir | Out-Null

foreach ($p in $packages) {
    try {
        $zip = Join-Path $CacheDir ([IO.Path]::GetFileName($p.Url))
        if (-not (Test-Path -LiteralPath $zip) -or (Get-FileHash -LiteralPath $zip -Algorithm SHA256).Hash -ne $p.Sha256.ToUpper()) {
            Write-Host "Downloading $($p.Name)..."
            [Net.ServicePointManager]::SecurityProtocol = [Net.ServicePointManager]::SecurityProtocol -bor [Net.SecurityProtocolType]::Tls12
            Invoke-WebRequest -Uri $p.Url -OutFile $zip -UseBasicParsing
        }
        $actual = (Get-FileHash -LiteralPath $zip -Algorithm SHA256).Hash
        if ($actual -ne $p.Sha256.ToUpper()) {
            Remove-Item -LiteralPath $zip -Force
            throw "SHA-256 mismatch for $($p.Name): expected $($p.Sha256), got $actual."
        }

        $extract = Join-Path $CacheDir ([IO.Path]::GetFileNameWithoutExtension($zip))
        if (Test-Path -LiteralPath $extract) { Remove-Item -LiteralPath $extract -Recurse -Force }
        Expand-Archive -LiteralPath $zip -DestinationPath $extract -Force

        foreach ($f in $p.Files) { Copy-Item -LiteralPath (Join-Path $extract "$($p.Root)/$f") -Destination $Destination -Force }
        foreach ($l in $p.Licenses) {
            $src = Join-Path $extract "$($p.Root)/$l"
            if (Test-Path -LiteralPath $src) { Copy-Item -LiteralPath $src -Destination $licenseDir -Force }
        }
        Write-Host "$($p.Name): ready."
    }
    catch {
        Write-Warning "Skipping $($p.Name): $($_.Exception.Message)"
    }
}
