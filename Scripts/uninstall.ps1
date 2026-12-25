param(
    [switch]$KeepData,
    [switch]$DeleteData,
    [switch]$SkipPrompts
)

$ErrorActionPreference = 'SilentlyContinue'

$InstallDir = Join-Path $env:LOCALAPPDATA 'ClipVault'
$StartMenuDir = Join-Path ([Environment]::GetFolderPath('Programs')) 'ClipVault'
$DesktopShortcut = Join-Path ([Environment]::GetFolderPath('Desktop')) 'ClipVault.lnk'
$RunKeyPath = 'HKCU:\SOFTWARE\Microsoft\Windows\CurrentVersion\Run'
$UninstallKeyPath = 'HKCU:\SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall\ClipVault'

Write-Host ''
Write-Host '=== Uninstalling ClipVault ===' -ForegroundColor Cyan

if (-not $SkipPrompts) {
    $confirm = Read-Host 'Stop ClipVault and remove shortcuts, auto-start, and installed files? (y/N)'
    if ($confirm -notmatch '^(y|yes)$') {
        Write-Host 'Uninstall cancelled.' -ForegroundColor Yellow
        exit 0
    }
}

# 1. Stop any running background ClipVault instance
$stopScript = Join-Path $PSScriptRoot 'stop.ps1'
if (Test-Path -LiteralPath $stopScript) {
    & $stopScript
}
else {
    Get-Process -Name 'ClipVault' -ErrorAction SilentlyContinue | ForEach-Object {
        try {
            if ($_.Path) { Start-Process -FilePath $_.Path -ArgumentList '--stop' -WindowStyle Hidden | Out-Null }
        } catch {}
    }
    Start-Sleep -Milliseconds 1200
    Get-Process -Name 'ClipVault' -ErrorAction SilentlyContinue | Stop-Process -Force -ErrorAction SilentlyContinue
}

# Detect saved Vault data locations before removing install folder
$vaultPaths = [System.Collections.Generic.HashSet[string]]::new([System.StringComparer]::OrdinalIgnoreCase)
$settingsCandidates = @(
    (Join-Path $InstallDir 'clipvault.settings.json'),
    (Join-Path (Split-Path -Parent $PSScriptRoot) 'bin\Release\net9.0-windows\clipvault.settings.json')
)
foreach ($sf in $settingsCandidates) {
    if (Test-Path -LiteralPath $sf) {
        try {
            $cfg = Get-Content -LiteralPath $sf -Raw | ConvertFrom-Json
            if ($cfg.VaultDirectory -and (Test-Path -LiteralPath $cfg.VaultDirectory)) {
                [void]$vaultPaths.Add([System.IO.Path]::GetFullPath($cfg.VaultDirectory))
            }
        } catch {}
    }
}

foreach ($candidate in @(
    (Join-Path $InstallDir 'Vault'),
    (Join-Path (Split-Path -Parent $PSScriptRoot) 'bin\Release\net9.0-windows\Vault')
)) {
    if (Test-Path -LiteralPath $candidate) {
        [void]$vaultPaths.Add([System.IO.Path]::GetFullPath($candidate))
    }
}

# 2. Remove auto-start registry entry
if (Get-ItemProperty -Path $RunKeyPath -Name 'ClipVault' -ErrorAction SilentlyContinue) {
    Remove-ItemProperty -Path $RunKeyPath -Name 'ClipVault' -ErrorAction SilentlyContinue
    Write-Host 'Removed Windows auto-start entry.' -ForegroundColor Green
}

# 3. Remove Windows Installed Apps registry entry
if (Test-Path -LiteralPath $UninstallKeyPath) {
    Remove-Item -Path $UninstallKeyPath -Recurse -Force -ErrorAction SilentlyContinue
    Write-Host 'Removed Windows Installed apps entry.' -ForegroundColor Green
}

# 4. Remove shortcuts
if (Test-Path -LiteralPath $DesktopShortcut) {
    Remove-Item -LiteralPath $DesktopShortcut -Force -ErrorAction SilentlyContinue
    Write-Host 'Removed Desktop shortcut.' -ForegroundColor Green
}
if (Test-Path -LiteralPath $StartMenuDir) {
    Remove-Item -LiteralPath $StartMenuDir -Recurse -Force -ErrorAction SilentlyContinue
    Write-Host 'Removed Start Menu shortcuts.' -ForegroundColor Green
}

# 5. Ask whether to remove saved clipboard history (default: KEEP data!)
$shouldDeleteData = $false
if ($DeleteData) {
    $shouldDeleteData = $true
}
elseif (-not $KeepData -and -not $SkipPrompts -and $vaultPaths.Count -gt 0) {
    Write-Host ''
    Write-Host 'Saved ClipVault data found at:' -ForegroundColor Yellow
    foreach ($vp in $vaultPaths) { Write-Host "  - $vp" }
    $ansData = Read-Host 'Also delete your saved clipboard history and settings? (y/N)'
    $shouldDeleteData = ($ansData -match '^(y|yes)$')
}

# 6. Remove installed app folder (%LocalAppData%\ClipVault)
Set-Location $env:TEMP
if (Test-Path -LiteralPath $InstallDir) {
    if ($shouldDeleteData) {
        Remove-Item -LiteralPath $InstallDir -Recurse -Force -ErrorAction SilentlyContinue
        Write-Host "Removed installed app folder and data: $InstallDir" -ForegroundColor Green
    }
    else {
        # Remove app files while preserving Vault/ and settings json inside InstallDir
        Get-ChildItem -LiteralPath $InstallDir -Force | Where-Object {
            $_.Name -notin @('Vault', 'clipvault.settings.json')
        } | ForEach-Object {
            Remove-Item -LiteralPath $_.FullName -Recurse -Force -ErrorAction SilentlyContinue
        }
        Write-Host "Removed installed app files (kept saved data in $InstallDir)." -ForegroundColor Green
    }
}

if ($shouldDeleteData) {
    foreach ($vp in $vaultPaths) {
        if (Test-Path -LiteralPath $vp) {
            Remove-Item -LiteralPath $vp -Recurse -Force -ErrorAction SilentlyContinue
            Write-Host "Deleted Vault data: $vp" -ForegroundColor Green
        }
    }
    foreach ($sf in $settingsCandidates) {
        if (Test-Path -LiteralPath $sf) {
            Remove-Item -LiteralPath $sf -Force -ErrorAction SilentlyContinue
        }
    }
}

Write-Host ''
Write-Host 'ClipVault uninstall complete!' -ForegroundColor Green
Write-Host ''
