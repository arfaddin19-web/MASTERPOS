# Keeps the cloudflared tunnel alive (public hotel URL). The Startup vbs
# only fires at LOGON, so a mid-session death (seen 12/17/2026: "signal
# terminated") left https://hotel.mpossoftware.com.np at Cloudflare
# error 1033/530 until manually restarted. Scheduled task "MasterPOS
# Tunnel Watchdog" runs this every 2 minutes. Kept in an apostrophe-free
# path on purpose: Task Scheduler mangles quoted paths containing '.
$ErrorActionPreference = 'SilentlyContinue'
if (Get-Process cloudflared -ErrorAction SilentlyContinue) { exit 0 }
$log = 'C:\MASTERPOS\.deploy\tunnel-watchdog.log'
Add-Content -Path $log -Value "[$(Get-Date -Format 'yyyy-MM-dd HH:mm:ss')] cloudflared down - restarting"
wscript.exe "$env:APPDATA\Microsoft\Windows\Start Menu\Programs\Startup\MasterPOS-Demo-Tunnel.vbs"
