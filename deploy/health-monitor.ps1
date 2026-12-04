<#
.SYNOPSIS
  External-ish uptime check for the cloud VPS, running from THIS machine
  (a different box than the server — so it catches the whole-VPS-down case
  the server's own watchdog cannot). Every 5 min via Task Scheduler
  ("MasterPOS VPS Health Monitor"). Writes only state CHANGES to the log
  (failures + recoveries, not heartbeats) and maintains
  C:\MASTERPOS\.deploy\monitor.ALERT while down — check for that file (or
  the log tail) when something looks wrong. Upgrade path: point the same
  check at healthchecks.io / an uptime SaaS for real notifications.
#>
param(
    [string]$Url = 'https://163.47.151.148.sslip.io/api/health'
)

$ErrorActionPreference = 'Stop'
$dir        = 'C:\MASTERPOS\.deploy'
$log        = Join-Path $dir 'monitor.log'
$failFile   = Join-Path $dir 'monitor.fails'
$alertFile  = Join-Path $dir 'monitor.ALERT'
$failCount  = 0

function Log([string]$m) { Add-Content -LiteralPath $log -Value "[$(Get-Date -Format s)] $m" }
New-Item -ItemType Directory -Path $dir -Force | Out-Null

try {
    $r = Invoke-WebRequest $Url -UseBasicParsing -TimeoutSec 20
    if ($r.StatusCode -ne 200 -or $r.Content -notmatch '"status"\s*:\s*"ok"') {
        throw "unexpected body: $($r.Content.Substring(0, [Math]::Min(120, $r.Content.Length)))"
    }
    # Healthy: clear state, note a recovery if we had been failing.
    Remove-Item $failFile -Force -ErrorAction SilentlyContinue
    if (Test-Path $alertFile) {
        Remove-Item $alertFile -Force
        Log "RECOVERED after $script:previousFails failed checks"
    }
    exit 0
} catch {
    $failCount = 1
    if (Test-Path $failFile) {
        $prev = 0
        try { $prev = [int](Get-Content $failFile -Raw).Trim() } catch { }
        $failCount = $prev + 1
    }
    Set-Content -LiteralPath $failFile -Value $failCount
    Log "FAIL #$failCount : $($_.Exception.Message)"
    if ($failCount -ge 3) {
        # 3 consecutive = ~15 min down: mark it loudly for the operator.
        Set-Content -LiteralPath $alertFile -Value "DOWN since $(Get-Date -Format s) ($failCount failed checks): $($_.Exception.Message)"
        Log "ALERT marker written ($failCount consecutive failures)"
    }
    exit 1
}
