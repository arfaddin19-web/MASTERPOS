# Runs from Inno's [UninstallRun]. Stops the API and the watchdog loop FIRST
# (otherwise the watchdog would revive the API while the uninstaller is
# deleting locked .dll/.exe files), then removes the scheduled task, firewall
# rules, and startup copy. Generated artifacts (pfx, Local config, logs) are
# deleted by [UninstallDelete] in the .iss; the Backups folder is INTENTION-
# ALLY left in place -- an uninstall shouldn't silently destroy backup files.

param(
    [string]$AppDir = "C:\MasterPOS"
)

$ErrorActionPreference = "Continue"

# 1. Tell any running watchdog to hold off (file may already be gone).
$flagPath = Join-Path $AppDir "maintenance.flag"
try { Set-Content -LiteralPath $flagPath -Value "uninstalling" -ErrorAction SilentlyContinue } catch { }

# 2. Stop the API.
Stop-Process -Name "MasterPOS.Api" -Force -ErrorAction SilentlyContinue
Start-Sleep -Seconds 1

# 3. Stop the watchdog powershell loop(s) launched from this AppDir.
Get-CimInstance Win32_Process -Filter "Name = 'powershell.exe'" -ErrorAction SilentlyContinue |
    Where-Object { $_.CommandLine -and $_.CommandLine -like "*$AppDir*tools*watchdog.ps1*" } |
    ForEach-Object {
        try { Stop-Process -Id $_.ProcessId -Force -ErrorAction Stop } catch { }
    }
Start-Sleep -Seconds 1

# 4. Remove the hidden logon task.
schtasks /Delete /TN "MasterPOS API Watchdog" /F 2>$null | Out-Null

# 4b. Stop the Phase 3 print agent (tray app) and remove ITS logon task.
# The agent's config in %ProgramData% is removed by [UninstallDelete] in
# the .iss (mirrors appsettings.Local.json being removed).
Stop-Process -Name "MasterPOS.PrintAgent" -Force -ErrorAction SilentlyContinue
schtasks /Delete /TN "MasterPOS Print Agent" /F 2>$null | Out-Null

# 5. Remove firewall rules (idempotent -- deleting a missing rule is fine).
netsh advfirewall firewall delete rule name="MasterPOS API 5285" 2>$null | Out-Null
netsh advfirewall firewall delete rule name="MasterPOS HTTPS 443" 2>$null | Out-Null

# 6. Remove the Startup-folder copy.
$startup = [Environment]::GetFolderPath('Startup')
if ($startup) {
    $startVbs = Join-Path $startup "MasterPOS-API.vbs"
    if (Test-Path $startVbs) { Remove-Item -LiteralPath $startVbs -Force -ErrorAction SilentlyContinue }
}