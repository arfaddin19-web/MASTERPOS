# Called by the installer as its final [Run] step, AFTER migration has
# succeeded. Removes the maintenance.flag the installer dropped before
# replacing files, then launches the (mutex-guarded) watchdog via its hidden
# vbs launcher -- the watchdog starts MasterPOS.Api.exe and keeps it alive.

param(
    [string]$AppDir = "C:\MasterPOS"
)

$flagPath = Join-Path $AppDir "maintenance.flag"
if (Test-Path $flagPath) { Remove-Item -LiteralPath $flagPath -Force }
$vbsPath = Join-Path $AppDir "tools\start-watchdog.vbs"
if (Test-Path $vbsPath) {
    Start-Process wscript.exe -ArgumentList "`"$vbsPath`"" -WindowStyle Hidden
}