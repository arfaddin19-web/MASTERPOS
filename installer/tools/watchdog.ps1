# MasterPOS API watchdog -- a single, long-running, hidden process (launched
# by start-watchdog.vbs via a logon scheduled task AND a Startup-folder vbs
# copy). It keeps MasterPOS.Api.exe alive:
#   - starts it if not running / not answering,
#   - restarts it if it stops answering (silently dies with no crash trace --
#     this has happened on live; the watchdog is the recovery),
#   - honors a maintenance.flag left by the installer during file
#     replacement, so an upgrade can stop the API without it being revived
#     mid-copy.
#
# Only one instance ever runs (named mutex elsewhere parked in tools).
# Logs go to {AppDir}\watchdog.log. Exits if the API exe is gone (uninstall).

param(
    [string]$AppDir = "C:\MasterPOS"
)

$ErrorActionPreference = "SilentlyContinue"
$logPath  = Join-Path $AppDir "watchdog.log"
$apiExe   = Join-Path $AppDir "MasterPOS.Api.exe"
$flagPath = Join-Path $AppDir "maintenance.flag"
$healthUrl = "http://127.0.0.1:5285/"

function Write-Log([string]$Msg) {
    Add-Content -LiteralPath $logPath -Value "[$(Get-Date -Format s)] $Msg" -ErrorAction SilentlyContinue
}

# Single-instance guard: if another watchdog (vbs from task or startup, or a
# stray from an earlier install) already holds the mutex, exit silently.
try {
    $mutex = New-Object System.Threading.Mutex($false, "Global\MasterPOS_Watchdog")
    if (-not $mutex.WaitOne(0)) { exit 0 }
} catch {
    # mutex creation failed (exotic locked-down box) -- run anyway.
    $mutex = $null
}

Write-Log "Watchdog started (pid $PID)."

while ($true) {
    Start-Sleep -Seconds 10

    # Uninstall or failed install: nothing to guard anymore -- exit.
    if (-not (Test-Path $apiExe)) {
        Write-Log "MasterPOS.Api.exe no longer present -- exiting watchdog."
        exit 0
    }

    # Installer mid-flight (replacing files): don't revive the API until the
    # new build is fully on disk and migration has run.
    if (Test-Path $flagPath) {
        # no logging here -- the installer may have emptied AppDir temporarily
        continue
    }

    # Health check.
    $healthy = $false
    try {
        $r = Invoke-WebRequest -Uri $healthUrl -UseBasicParsing -TimeoutSec 5
        $healthy = ($r.StatusCode -eq 200)
    } catch { $healthy = $false }

    if ($healthy) { continue }

    # Not healthy. If something is still bound to the port or a zombie process
    # lingers, clear it before starting fresh.
    $proc = @(Get-Process -Name "MasterPOS.Api" -ErrorAction SilentlyContinue)
    if ($proc.Count -gt 0 ) {
        Write-Log "API process present but unhealthy -- killing (count=$($proc.Count))."
        $proc | Stop-Process -Force
        Start-Sleep -Seconds 2
    }

    Write-Log "Starting MasterPOS.Api.exe ..."
    $env:ASPNETCORE_ENVIRONMENT = "Production"
    $p = Start-Process -FilePath $apiExe `
        -WorkingDirectory $AppDir `
        -WindowStyle Hidden `
        -RedirectStandardOutput (Join-Path $AppDir "api-out.log") `
        -RedirectStandardError  (Join-Path $AppDir "api-err.log") `
        -PassThru
    Write-Log "Launched pid $($p.Id)."
}