param(
    [string]$SourceDir = '',
    [switch]$SkipPrompts,
    [switch]$CreateDesktopShortcut = $true,
    [switch]$StartWithWindows
)

$ErrorActionPreference = 'Stop'

$InstallDir = Join-Path $env:LOCALAPPDATA 'ClipVault'
$StartMenuDir = Join-Path ([Environment]::GetFolderPath('Programs')) 'ClipVault'
$DesktopDir = [Environment]::GetFolderPath('Desktop')
$RunKeyPath = 'HKCU:\SOFTWARE\Microsoft\Windows\CurrentVersion\Run'
$UninstallKeyPath = 'HKCU:\SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall\ClipVault'

if ([string]::IsNullOrWhiteSpace($SourceDir)) {
    $repoRoot = Split-Path -Parent $PSScriptRoot
    $releaseCandidate = Join-Path $repoRoot 'bin\Release\net9.0-windows'
    if (Test-Path (Join-Path $releaseCandidate 'ClipVault.exe')) {
        $SourceDir = $releaseCandidate
    }
    elseif (Test-Path (Join-Path $repoRoot 'ClipVault.exe')) {
        $SourceDir = $repoRoot
    }
    else {
        throw "Could not find built ClipVault.exe. Build the project in Release mode first."
    }
}

Write-Host ''
Write-Host '=== Installing ClipVault ===' -ForegroundColor Cyan
Write-Host "Source : $SourceDir"
Write-Host "Target : $InstallDir"

# Stop running instance if any
$stopScript = Join-Path $PSScriptRoot 'stop.ps1'
if (Test-Path -LiteralPath $stopScript) {
    & $stopScript -Silent
}

# Copy app files (preserve any existing Vault data & settings in target!)
New-Item -ItemType Directory -Path $InstallDir -Force | Out-Null
Get-ChildItem -LiteralPath $SourceDir -Force | Where-Object {
    $_.Name -notin @('Vault', 'clipvault.settings.json', 'selftest_result.txt')
} | ForEach-Object {
    Copy-Item -LiteralPath $_.FullName -Destination $InstallDir -Recurse -Force
}

$ExePath = Join-Path $InstallDir 'ClipVault.exe'
$InstalledStopScript = Join-Path $InstallDir 'Scripts\stop.ps1'
$InstalledUninstallScript = Join-Path $InstallDir 'Scripts\uninstall.ps1'

# Create shortcuts via WScript.Shell
$WshShell = New-Object -ComObject WScript.Shell
New-Item -ItemType Directory -Path $StartMenuDir -Force | Out-Null

function New-Shortcut {
    param(
        [string]$ShortcutPath,
        [string]$TargetPath,
        [string]$Arguments = '',
        [string]$WorkingDirectory = $InstallDir,
        [string]$Description = '',
        [string]$IconLocation = "$ExePath,0"
    )
    $sc = $WshShell.CreateShortcut($ShortcutPath)
    $sc.TargetPath = $TargetPath
    $sc.Arguments = $Arguments
    $sc.WorkingDirectory = $WorkingDirectory
    $sc.Description = $Description
    if ($IconLocation) { $sc.IconLocation = $IconLocation }
    $sc.Save()
}

New-Shortcut -ShortcutPath (Join-Path $StartMenuDir 'ClipVault.lnk') `
    -TargetPath $ExePath `
    -Description 'Open ClipVault unlimited clipboard manager'

New-Shortcut -ShortcutPath (Join-Path $StartMenuDir 'Stop ClipVault.lnk') `
    -TargetPath 'powershell.exe' `
    -Arguments "-NoProfile -ExecutionPolicy Bypass -File `"$InstalledStopScript`"" `
    -Description 'Stop running ClipVault background process'

New-Shortcut -ShortcutPath (Join-Path $StartMenuDir 'Uninstall ClipVault.lnk') `
    -TargetPath 'powershell.exe' `
    -Arguments "-NoProfile -ExecutionPolicy Bypass -File `"$InstalledUninstallScript`"" `
    -Description 'Uninstall ClipVault'

if (-not $SkipPrompts) {
    $ansDesktop = Read-Host 'Create a Desktop shortcut? (Y/n)'
    $CreateDesktopShortcut = ($ansDesktop -notmatch '^(n|no)$')

    $ansStartup = Read-Host 'Start ClipVault automatically with Windows (minimized to tray)? (y/N)'
    $StartWithWindows = ($ansStartup -match '^(y|yes)$')
}

if ($CreateDesktopShortcut) {
    New-Shortcut -ShortcutPath (Join-Path $DesktopDir 'ClipVault.lnk') `
        -TargetPath $ExePath `
        -Description 'Open ClipVault unlimited clipboard manager'
}

if ($StartWithWindows) {
    if (-not (Test-Path $RunKeyPath)) { New-Item -Path $RunKeyPath -Force | Out-Null }
    Set-ItemProperty -Path $RunKeyPath -Name 'ClipVault' -Value "`"$ExePath`" --tray"
}

# Register in Windows Settings -> Apps -> Installed apps (per-user, no admin required)
New-Item -Path $UninstallKeyPath -Force | Out-Null
$uninstallCmd = "powershell.exe -NoProfile -ExecutionPolicy Bypass -File `"$InstalledUninstallScript`""
$sizeKb = [math]::Ceiling(((Get-ChildItem -LiteralPath $InstallDir -Recurse -File -ErrorAction SilentlyContinue | Measure-Object Length -Sum).Sum) / 1KB)

Set-ItemProperty -Path $UninstallKeyPath -Name 'DisplayName' -Value 'ClipVault'
Set-ItemProperty -Path $UninstallKeyPath -Name 'DisplayVersion' -Value '1.0.0'
Set-ItemProperty -Path $UninstallKeyPath -Name 'Publisher' -Value 'ClipVault Local'
Set-ItemProperty -Path $UninstallKeyPath -Name 'InstallLocation' -Value $InstallDir
Set-ItemProperty -Path $UninstallKeyPath -Name 'DisplayIcon' -Value $ExePath
Set-ItemProperty -Path $UninstallKeyPath -Name 'UninstallString' -Value $uninstallCmd
Set-ItemProperty -Path $UninstallKeyPath -Name 'QuietUninstallString' -Value "$uninstallCmd -KeepData -SkipPrompts"
Set-ItemProperty -Path $UninstallKeyPath -Name 'EstimatedSize' -Value ([int]$sizeKb) -Type DWord
Set-ItemProperty -Path $UninstallKeyPath -Name 'NoModify' -Value 1 -Type DWord
Set-ItemProperty -Path $UninstallKeyPath -Name 'NoRepair' -Value 1 -Type DWord

Write-Host ''
Write-Host 'ClipVault installed successfully!' -ForegroundColor Green
Write-Host "  - App folder : $InstallDir"
Write-Host "  - Start Menu : $StartMenuDir (includes Stop & Uninstall)"
Write-Host '  - Windows Apps list: registered under Installed apps (ClipVault)'
if ($StartWithWindows) {
    Write-Host '  - Auto-start : Enabled (minimized to tray)'
}
Write-Host ''

if (-not $SkipPrompts) {
    $ansLaunch = Read-Host 'Launch ClipVault now? (Y/n)'
    if ($ansLaunch -notmatch '^(n|no)$') {
        Start-Process -FilePath $ExePath | Out-Null
    }
}
