# Keeps the cloudflared tunnel ALIVE AND REACHABLE (public hotel URL).
# The Startup vbs only fires at LOGON; scheduled task "MasterPOS Tunnel
# Watchdog" runs this every 2 minutes (StartWhenAvailable, so missed runs
# fire on wake).
#
# Two failure modes are covered (both seen 12/17-18/2026):
#   1. process dead  -> restart immediately;
#   2. process ALIVE but the edge connections are dead (URL returns 530/1033
#      while Get-Process still shows cloudflared -- the "zombie") -> probe
#      https://hotel.mpossoftware.com.np/api/health and restart only after
#      3 CONSECUTIVE failed probes (~6 min), so one slow response never
#      causes a restart flap. Success resets the counter.
# Kept in an apostrophe-free path on purpose: Task Scheduler mangles quoted
# paths containing '.
$ErrorActionPreference = 'SilentlyContinue'
$probe = 'https://hotel.mpossoftware.com.np/api/health'
$failFile = 'C:\MASTERPOS\.deploy\tunnel-failcount.txt'
$log = 'C:\MASTERPOS\.deploy\tunnel-watchdog.log'

$haveProcess = [bool](Get-Process cloudflared)
$reachable = $false
if ($haveProcess) {
    try {
        $r = Invoke-WebRequest -Uri $probe -UseBasicParsing -TimeoutSec 10
        if ($r.StatusCode -eq 200) { $reachable = $true }
    } catch { }
}

if ($reachable) {
    Remove-Item $failFile -Force
    exit 0
}

if (-not $haveProcess) {
    Add-Content -Path $log -Value "[$(Get-Date -Format 'yyyy-MM-dd HH:mm:ss')] cloudflared down - restarting"
} else {
    $count = 0
    if (Test-Path $failFile) { $count = [int](Get-Content $failFile -Raw).Trim() }
    $count++
    Set-Content -Path $failFile -Value $count
    if ($count -lt 3) { exit 0 }   # 1st/2nd failed probe: give it a chance
    Add-Content -Path $log -Value "[$(Get-Date -Format 'yyyy-MM-dd HH:mm:ss')] URL unreachable for $count checks while process alive - restarting zombie"
    Stop-Process -Name cloudflared -Force
    Start-Sleep -Seconds 2
}

wscript.exe "$env:APPDATA\Microsoft\Windows\Start Menu\Programs\Startup\MasterPOS-Demo-Tunnel.vbs"
