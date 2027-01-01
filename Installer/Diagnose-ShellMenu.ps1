# Collects what is needed to find out why Tiny's Windows 11 right-click menu does nothing.
# Run it from the install folder (Tiny\Shell). No administrator permission is needed.
#   -TestLaunch  also starts Tiny three ways on a small test file (like the classic menu, inside the menu package,
#                and through the package's app entry) and shows what each one logged. A few Tiny windows may flash.
# The report is saved to your Desktop (Tiny-diagnostics.txt) and copied to the clipboard.
param([string]$AppDir, [switch]$TestLaunch)

if (-not $AppDir) { $AppDir = Split-Path -Parent $PSScriptRoot }   # this script lives in <app>\Shell
$report = New-Object System.Text.StringBuilder

function Section([string]$Title, $Body) {
    [void]$report.AppendLine('')
    [void]$report.AppendLine("===== $Title")
    $text = ($Body | Out-String).TrimEnd()
    [void]$report.AppendLine($(if ($text) { $text } else { '(nothing found)' }))
}

function Tail([string]$Path, [int]$Lines) {
    if (Test-Path -LiteralPath $Path) { Get-Content -LiteralPath $Path -Tail $Lines } else { "(file not found: $Path)" }
}

Section 'Windows' ([Environment]::OSVersion.VersionString)
Section 'Install folder' $AppDir
Section 'Key files' (Get-ChildItem -LiteralPath $AppDir -File -ErrorAction SilentlyContinue |
    Where-Object { $_.Name -match '^(Tiny\.exe|Tiny\.pri|resources\.pri)$' } |
    Select-Object Name, Length, LastWriteTime | Format-Table -AutoSize)
Section 'Shell folder' (Get-ChildItem -LiteralPath (Join-Path $AppDir 'Shell') -ErrorAction SilentlyContinue |
    Select-Object Name, Length, LastWriteTime | Format-Table -AutoSize)
$verbKeys = @('Software\Classes\*\shell\TinyCompress', 'Software\Classes\SystemFileAssociations\.tiny\shell\restoreOriginal',
              'Software\Classes\Tiny.File\shell\extract', 'Software\Classes\*\shell\TinyModernMenu', 'Software\Classes\Tiny.File\shell\TinyModernMenu')
$classic = foreach ($hive in @(@{ Name = 'HKCU'; Root = [Microsoft.Win32.Registry]::CurrentUser },
                               @{ Name = 'HKLM'; Root = [Microsoft.Win32.RegistryKey]::OpenBaseKey([Microsoft.Win32.RegistryHive]::LocalMachine, [Microsoft.Win32.RegistryView]::Registry64) })) {
    foreach ($k in $verbKeys) {
        $key = $hive.Root.OpenSubKey($k)
        if ($key) {
            $cmdKey = $key.OpenSubKey('command')
            '{0}\{1}  ->  {2}' -f $hive.Name, $k, $(if ($cmdKey) { $cmdKey.GetValue('') } else { '(no command)' })
            $key.Close()
        }
    }
}
Section 'Classic menu entries found (more than one for the same command = it shows twice)' $classic
Section 'Menu package' (Get-AppxPackage -Name Tiny.ShellMenu -ErrorAction SilentlyContinue |
    Select-Object Name, Version, Status, SignatureKind, InstallLocation | Format-List)
Section 'Trusted certificate' (Get-ChildItem Cert:\LocalMachine\TrustedPeople -ErrorAction SilentlyContinue |
    Where-Object { $_.Subject -eq 'CN=Tiny Shell Menu' } | Select-Object Subject, Thumbprint, NotAfter | Format-List)
Section '.NET runtimes' $(try { (& dotnet --list-runtimes 2>&1) -join "`n" } catch { 'dotnet not on PATH' })
Section 'Handler log: C:\ProgramData\Tiny\shell-handler.log (last 40 lines)' (Tail 'C:\ProgramData\Tiny\shell-handler.log' 40)
Section 'Launch log: C:\ProgramData\Tiny\launch.log (last 30 lines)' (Tail 'C:\ProgramData\Tiny\launch.log' 30)
Section 'Setup log (last 20 lines)' (Tail (Join-Path $env:LOCALAPPDATA 'Tiny\shell-menu-setup.log') 20)
Section 'App startup errors (last 25 lines)' (Tail (Join-Path $env:LOCALAPPDATA 'Tiny\startup-errors.log') 25)
Section 'Application event log errors mentioning Tiny or dllhost (last 12 hours)' (
    Get-WinEvent -FilterHashtable @{ LogName = 'Application'; Level = 1, 2; StartTime = (Get-Date).AddHours(-12) } -ErrorAction SilentlyContinue |
        Where-Object { $_.Message -match 'Tiny|dllhost' } | Select-Object -First 6 |
        ForEach-Object { '{0}  {1}: {2}' -f $_.TimeCreated, $_.ProviderName, (($_.Message -split "`r?`n" | Select-Object -First 4) -join ' | ') })
Section 'Package deployment events mentioning Tiny' (
    Get-WinEvent -LogName 'Microsoft-Windows-AppXDeploymentServer/Operational' -MaxEvents 80 -ErrorAction SilentlyContinue |
        Where-Object { $_.Message -match 'Tiny' } | Select-Object -First 5 |
        ForEach-Object { '{0}  id {1}: {2}' -f $_.TimeCreated, $_.Id, (($_.Message -split "`r?`n" | Select-Object -First 2) -join ' | ') })

if ($TestLaunch) {
    $exe = Join-Path $AppDir 'Tiny.exe'
    $launchLog = 'C:\ProgramData\Tiny\launch.log'
    $package = Get-AppxPackage -Name Tiny.ShellMenu -ErrorAction SilentlyContinue
    $testFile = Join-Path $env:TEMP 'tiny-launch-test.txt'
    Set-Content -LiteralPath $testFile -Value ('Tiny launch test. ' * 500)
    $quoted = '"' + $testFile + '"'

    function Run-Test([string]$Title, [scriptblock]$Start) {
        $before = if (Test-Path -LiteralPath $launchLog) { @(Get-Content -LiteralPath $launchLog).Count } else { 0 }
        try { & $Start } catch { Section "$Title - could not start" $_.Exception.Message; return }
        Start-Sleep -Seconds 6
        $new = if (Test-Path -LiteralPath $launchLog) { @(Get-Content -LiteralPath $launchLog | Select-Object -Skip $before) } else { @() }
        Section $Title $(if ($new) { $new } else { 'Tiny wrote nothing to launch.log (it did not start, or died before any code ran).' })
    }

    Run-Test 'Test 1: plain start (what the classic menu does)' { Start-Process -FilePath $exe -ArgumentList @('--compress', $quoted) }
    if ($package) {
        Run-Test 'Test 2: started inside the menu package (what the Windows 11 menu used to do)' {
            Invoke-CommandInDesktopPackage -PackageFamilyName $package.PackageFamilyName -AppId 'Tiny' -Command $exe -Args "--compress $quoted"
        }
        Run-Test 'Test 3: through the package app entry (with package identity)' {
            Start-Process -FilePath 'explorer.exe' -ArgumentList ('shell:AppsFolder\' + $package.PackageFamilyName + '!Tiny')
        }
    }
    Remove-Item -LiteralPath $testFile, (Join-Path $env:TEMP 'tiny-launch-test.tiny') -Force -ErrorAction SilentlyContinue
    Section 'App startup errors after the tests (last 12 lines)' (Tail (Join-Path $env:LOCALAPPDATA 'Tiny\startup-errors.log') 12)
}

$file = Join-Path ([Environment]::GetFolderPath('Desktop')) 'Tiny-diagnostics.txt'
$report.ToString() | Set-Content -LiteralPath $file -Encoding UTF8
try { $report.ToString() | Set-Clipboard } catch { }
Write-Host "Saved to $file and copied to the clipboard. Paste it into the chat."
