param(
    [switch]$Silent
)

$ErrorActionPreference = 'SilentlyContinue'

$procs = @(Get-Process -Name 'ClipVault' -ErrorAction SilentlyContinue)
if ($procs.Count -eq 0) {
    if (-not $Silent) {
        Write-Host 'ClipVault is not currently running.' -ForegroundColor Yellow
    }
    exit 0
}

# Try graceful shutdown using --stop signal first
$exePath = $procs[0].Path
if ($exePath -and (Test-Path -LiteralPath $exePath)) {
    try {
        Start-Process -FilePath $exePath -ArgumentList '--stop' -WindowStyle Hidden | Out-Null
    }
    catch {}
}

$deadline = (Get-Date).AddSeconds(4)
while ((Get-Date) -lt $deadline) {
    $remaining = @(Get-Process -Name 'ClipVault' -ErrorAction SilentlyContinue)
    if ($remaining.Count -eq 0) {
        if (-not $Silent) {
            Write-Host 'ClipVault stopped cleanly.' -ForegroundColor Green
        }
        exit 0
    }
    Start-Sleep -Milliseconds 150
}

# Fallback force-stop if still hanging
Get-Process -Name 'ClipVault' -ErrorAction SilentlyContinue | Stop-Process -Force -ErrorAction SilentlyContinue
if (-not $Silent) {
    Write-Host 'ClipVault background process stopped.' -ForegroundColor Green
}
exit 0
