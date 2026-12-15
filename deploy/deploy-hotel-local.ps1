<#
.SYNOPSIS
  Deploys the CURRENT repo to the LOCAL HOTEL instance (C:\apibuild-hotel,
  port 5286) -- the hotel-edition twin of deploy-local.ps1 (which serves the
  restaurant/POS edition on 5285/443). Both instances share one database and
  one codebase; only the FRONTEND EDITION differs (npx vite build --mode
  hotel vs plain) plus two config facts:

    Server:Url = http://0.0.0.0:5286   (HttpsUrl blank -- 443 stays with
                                         the restaurant instance)
    PrintJobs:Mode = CloudRelay        (THIS process must NOT drain the
                                         print queue: the drainer's fetch is
                                         read-then-write, so two LocalQueue
                                         processes over one database would
                                         double-print. Exactly one drainer
                                         per install -- the 5285 instance.)

  Steps mirror deploy-local.ps1: build the hotel frontend, park the HOTEL
  watchdog mutex (Global\MasterPOS_Hotel_Watchdog), stop ONLY the hotel-dir
  processes, publish, robocopy with the live-config exclusions, fresh
  wwwroot LAST (no aqsa-kitchen site -- that belongs to the restaurant
  instance), prune stale assets, start + health-check 5286 + SPA hash.

  Run it alongside deploy-local.ps1 for every change that must reach BOTH
  local surfaces:
      powershell -File deploy\deploy-local.ps1        (restaurant, 5285)
      powershell -File deploy\deploy-hotel-local.ps1  (hotel, 5286)
#>
param()

$ErrorActionPreference = 'Stop'
$repo        = Split-Path -Parent $PSScriptRoot
$apiProj     = Join-Path $repo 'backend\src\MasterPOS.Api\MasterPOS.Api.csproj'
$dist        = Join-Path $repo 'frontend\dist'
$live        = 'C:\apibuild-hotel'
$publishTemp = Join-Path $repo '.publish-temp'

function Fail([string]$m) { throw $m }
function RobocopyOk([string]$what) {
    # robocopy: 0 = no copy, 1-7 = files copied, >=8 = failure.
    if ($LASTEXITCODE -ge 8) { Fail "robocopy failed for $what (exit $LASTEXITCODE)" }
}

Write-Host '==> 1/8 Building the frontend (hotel edition)...' -ForegroundColor Cyan
Push-Location (Join-Path $repo 'frontend')
& npx vite build --mode hotel
$buildExit = $LASTEXITCODE
Pop-Location
if ($buildExit -ne 0) { Fail 'vite hotel build failed.' }
# Prove the edition before it goes anywhere near the live wwwroot: the PWA
# manifest name is written from PRODUCT_NAME at build time.
$manifest = [System.IO.File]::ReadAllText((Join-Path $dist 'manifest.webmanifest'), [System.Text.UTF8Encoding]::new($false))
if ($manifest -notmatch 'MPOS Hotel') { Fail 'dist is NOT the hotel edition (manifest name check).' }

# Same watchdog race as deploy-local: park THIS instance's watchdog for the
# copy (mutex ownership dies with this process, so a crash can never leave
# it switched off).
$watchdogMutex = New-Object System.Threading.Mutex($false, 'Global\MasterPOS_Hotel_Watchdog')
$watchdogParked = $watchdogMutex.WaitOne(0)
if (-not $watchdogParked) { $watchdogParked = $watchdogMutex.WaitOne(15000) }
Write-Host ('   watchdog ' + $(if ($watchdogParked) { 'parked for the deploy (mutex held)' } else { 'NOT parked -- a run is holding the mutex; copying anyway' })) -ForegroundColor DarkGray

Write-Host '==> 2/8 Stopping the hotel API (hotel dir only)...' -ForegroundColor Cyan
Get-Process MasterPOS.Api -ErrorAction SilentlyContinue | Where-Object {
    try { $_.Path -like "$live\*" } catch { $false }
} | Stop-Process -Force -ErrorAction SilentlyContinue
Start-Sleep -Seconds 1

Write-Host '==> 3/8 Publishing Production/win-x64...' -ForegroundColor Cyan
if (Test-Path $publishTemp) { Remove-Item $publishTemp -Recurse -Force }
& dotnet publish $apiProj -c Production -r win-x64 --self-contained true -o $publishTemp --nologo -v q
if ($LASTEXITCODE -ne 0) { Fail 'dotnet publish failed.' }

Write-Host '==> 4/8 Copying to C:\apibuild-hotel (live config protected)...' -ForegroundColor Cyan
# Same exclusion list as deploy-local PLUS the runtime state the hotel dir
# owns itself (logs, watchdog files are never in the publish output anyway).
# /E never mirrors, so appsettings.json / Local / license.dat survive.
& robocopy $publishTemp $live /E `
    /XD wwwroot Migrations Pages ViewModels Properties DataLogs Data Backups `
    /XF *.pubxml appsettings*.json *.log maintenance.flag san-record.txt `
    /R:2 /W:2 /NFL /NDL /NP | Out-Null
RobocopyOk 'API files'

if (-not (Test-Path (Join-Path $live 'appsettings.json'))) {
    Fail 'C:\apibuild-hotel\appsettings.json is missing -- the hotel config (5286 / CloudRelay) must never be reseeded from the repo template.'
}

Write-Host '==> 5/8 Fresh hotel frontend into wwwroot (LAST)...' -ForegroundColor Cyan
& robocopy $dist (Join-Path $live 'wwwroot') /E /R:2 /W:2 /NFL /NDL /NP | Out-Null
RobocopyOk 'frontend'

Write-Host '==> 6/8 (skipped: no marketing site on the hotel instance)' -ForegroundColor DarkGray

Write-Host '==> 7/8 Pruning stale hashed assets...' -ForegroundColor Cyan
$keep = @(Get-ChildItem (Join-Path $dist 'assets') -File -ErrorAction SilentlyContinue | ForEach-Object Name)
$stale = @(Get-ChildItem (Join-Path $live 'wwwroot\assets') -File -ErrorAction SilentlyContinue |
    Where-Object { $keep -notcontains $_.Name })
foreach ($f in $stale) { Remove-Item $f.FullName -Force }
Write-Host "   removed $($stale.Count) stale asset(s)"

Write-Host '==> 8/8 Starting the hotel API + health check...' -ForegroundColor Cyan
$prevEnv = $env:ASPNETCORE_ENVIRONMENT
$env:ASPNETCORE_ENVIRONMENT = 'Production'   # ONLY this -- Server:Url binds 5286
Start-Process -FilePath (Join-Path $live 'MasterPOS.Api.exe') -WorkingDirectory $live
if ($prevEnv) { $env:ASPNETCORE_ENVIRONMENT = $prevEnv } else { Remove-Item Env:ASPNETCORE_ENVIRONMENT -ErrorAction SilentlyContinue }

$health = $null
for ($i = 1; $i -le 30; $i++) {
    Start-Sleep -Seconds 2
    try {
        $r = Invoke-WebRequest 'http://127.0.0.1:5286/api/health' -UseBasicParsing -TimeoutSec 5
        if ($r.StatusCode -eq 200) { $health = $r.Content; break }
    } catch { }
}
if (-not $health) {
    Fail 'Hotel API did not become healthy -- check C:\apibuild-hotel\api-err.log (pending migrations first, per AGENTS.md).'
}
Write-Host "   $health" -ForegroundColor Green

# The SPA hash the server now serves vs the fresh dist -- must match.
$liveHash = if ((Get-Content (Join-Path $live 'wwwroot\index.html') -Raw) -match 'assets/index-[\w-]+\.js') { $Matches[0] } else { '?' }
$distHash = if ((Get-Content (Join-Path $dist 'index.html') -Raw) -match 'assets/index-[\w-]+\.js') { $Matches[0] } else { '?' }
if ($liveHash -ne $distHash) { Fail "wwwroot mismatch: live=$liveHash dist=$distHash" }
Write-Host "   SPA $liveHash == dist" -ForegroundColor Green

# The restaurant instance must be untouched by this deploy.
try {
    $pos = Invoke-WebRequest 'http://127.0.0.1:5285/api/health' -UseBasicParsing -TimeoutSec 5
    Write-Host "   restaurant 5285 still healthy ($($pos.StatusCode))" -ForegroundColor Green
} catch {
    Write-Host '   WARNING: restaurant 5285 did not answer -- run deploy-local.ps1 to bring it back.' -ForegroundColor Yellow
}

if ($watchdogParked) {
    try { $watchdogMutex.ReleaseMutex() } catch { }
}
$watchdogMutex.Dispose()
Write-Host '   watchdog resumed' -ForegroundColor DarkGray

Write-Host 'DEPLOY_HOTEL_LOCAL_OK' -ForegroundColor Green
