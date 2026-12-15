<#
.SYNOPSIS
  Deploys the CURRENT repo to the local live server (C:\apibuild17, port
  5285/443) — the on-prem counterpart of deploy-cloud.ps1. This script IS
  AGENTS.md's "THE format of a live deploy" automated, traps included:

  1. builds the frontend fresh (npx vite build),
  2. STOPS the live API first (its DLLs are locked while running),
  3. publishes Production/win-x64 to .publish-temp,
  4. robocopy to C:\apibuild17 EXCLUDING wwwroot (the publish copy is
     stale), Migrations/Pages/ViewModels/Properties/DataLogs, *.pubxml and
     ALL appsettings*.json (the live file holds this site's real values —
     cert password etc. — and must never be overwritten; repo copies are
     templates),
  5. copies the FRESH frontend into wwwroot LAST (so the SPA can never be
     older than the API it talks to), after seeding appsettings.json ONLY
     when missing,
  6. copies the Aqsa Kitchen marketing site into wwwroot\site (served by
     THIS API so its ordering calls are same-origin -- no CORS),
  7. PRUNES wwwroot\assets files not present in the fresh dist (stale
     hashed chunks accumulate otherwise),
  8. starts the API with ONLY ASPNETCORE_ENVIRONMENT=Production (never
     ASPNETCORE_URLS — Server:Url drives the bind) and polls /api/health.

  Run it for EVERY change that must reach the shop floor:
      powershell -File deploy\deploy-local.ps1   (and deploy-cloud.ps1 for the VPS)
#>
param()

$ErrorActionPreference = 'Stop'
$repo        = Split-Path -Parent $PSScriptRoot
$apiProj     = Join-Path $repo 'backend\src\MasterPOS.Api\MasterPOS.Api.csproj'
$dist        = Join-Path $repo 'frontend\dist'
$live        = 'C:\apibuild17'
$publishTemp = Join-Path $repo '.publish-temp'

function Fail([string]$m) { throw $m }
function RobocopyOk([string]$what) {
    # robocopy: 0 = no copy, 1-7 = files copied, >=8 = failure.
    if ($LASTEXITCODE -ge 8) { Fail "robocopy failed for $what (exit $LASTEXITCODE)" }
}

Write-Host '==> 1/8 Building the frontend...' -ForegroundColor Cyan
Push-Location (Join-Path $repo 'frontend')
& npx vite build
if ($LASTEXITCODE -ne 0) { Pop-Location; Fail 'vite build failed.' }
Pop-Location

# THE WATCHDOG RACE (bit us on 12/10/2026): the self-healing watchdog runs
# every 2 minutes and restarts the API whenever 5285 goes quiet -- including
# while we are copying files over it. It grabbed the app mid-deploy, locked
# the DLLs, and robocopy failed (exit 11), leaving C:\apibuild17 half-updated.
# watchdog-api.ps1 takes THIS named mutex before doing anything, so holding it
# parks the watchdog for the duration of the copy -- and because mutex
# ownership dies with this process, a crashed deploy can never leave the
# watchdog switched off: it simply resumes on its next scheduled run.
$watchdogMutex = New-Object System.Threading.Mutex($false, 'Global\MasterPOS_Watchdog')
$watchdogParked = $watchdogMutex.WaitOne(0)
if (-not $watchdogParked) { $watchdogParked = $watchdogMutex.WaitOne(15000) }
Write-Host ('   watchdog ' + $(if ($watchdogParked) { 'parked for the deploy (mutex held)' } else { 'NOT parked -- a run is holding the mutex; copying anyway' })) -ForegroundColor DarkGray

Write-Host '==> 2/8 Stopping the live API...' -ForegroundColor Cyan
# Scoped to THIS install's directory: the hotel instance (C:\apibuild-hotel,
# port 5286) is a separate process -- a restaurant deploy must not stop it
# (its watchdog would only revive it with the OLD hotel-dir binaries).
Get-Process MasterPOS.Api -ErrorAction SilentlyContinue | Where-Object {
    try { $_.Path -like "$live\*" } catch { $false }
} | Stop-Process -Force -ErrorAction SilentlyContinue
Start-Sleep -Seconds 1

Write-Host '==> 3/8 Publishing Production/win-x64...' -ForegroundColor Cyan
if (Test-Path $publishTemp) { Remove-Item $publishTemp -Recurse -Force }
& dotnet publish $apiProj -c Production -r win-x64 --self-contained true -o $publishTemp --nologo -v q
if ($LASTEXITCODE -ne 0) { Fail 'dotnet publish failed.' }

Write-Host '==> 4/8 Copying to C:\apibuild17 (live config protected)...' -ForegroundColor Cyan
# /E (never mirror -- mirroring with exclusions would DELETE the excluded
# wwwroot). Exclusions are AGENTS.md's list verbatim.
& robocopy $publishTemp $live /E `
    /XD wwwroot Migrations Pages ViewModels Properties DataLogs `
    /XF *.pubxml appsettings*.json `
    /R:2 /W:2 /NFL /NDL /NP | Out-Null
RobocopyOk 'API files'

if (-not (Test-Path (Join-Path $live 'appsettings.json'))) {
    Copy-Item (Join-Path $repo 'backend\src\MasterPOS.Api\appsettings.json') (Join-Path $live 'appsettings.json')
    Write-Host '   seeded missing appsettings.json from the template' -ForegroundColor Yellow
}

Write-Host '==> 5/8 Fresh frontend into wwwroot (LAST)...' -ForegroundColor Cyan
& robocopy $dist (Join-Path $live 'wwwroot') /E /R:2 /W:2 /NFL /NDL /NP | Out-Null
RobocopyOk 'frontend'

Write-Host '==> 6/8 Copying the Aqsa Kitchen website into wwwroot\site...' -ForegroundColor Cyan
# Served by THIS api, so the site's ordering calls are same-origin: its
# js/config.js apiBase stays '' and no CORS entry is ever needed.
& robocopy (Join-Path $repo 'aqsa-kitchen') (Join-Path $live 'wwwroot\site') /E /R:2 /W:2 /NFL /NDL /NP | Out-Null
RobocopyOk 'website'

Write-Host '==> 7/8 Pruning stale hashed assets...' -ForegroundColor Cyan
$keep = @(Get-ChildItem (Join-Path $dist 'assets') -File -ErrorAction SilentlyContinue | ForEach-Object Name)
$stale = @(Get-ChildItem (Join-Path $live 'wwwroot\assets') -File -ErrorAction SilentlyContinue |
    Where-Object { $keep -notcontains $_.Name })
foreach ($f in $stale) { Remove-Item $f.FullName -Force }
Write-Host "   removed $($stale.Count) stale asset(s)"

Write-Host '==> 8/8 Starting the API + health check...' -ForegroundColor Cyan
$prevEnv = $env:ASPNETCORE_ENVIRONMENT
$env:ASPNETCORE_ENVIRONMENT = 'Production'   # ONLY this -- Server:Url binds the ports
Start-Process -FilePath (Join-Path $live 'MasterPOS.Api.exe') -WorkingDirectory $live
if ($prevEnv) { $env:ASPNETCORE_ENVIRONMENT = $prevEnv } else { Remove-Item Env:ASPNETCORE_ENVIRONMENT -ErrorAction SilentlyContinue }

$health = $null
for ($i = 1; $i -le 30; $i++) {
    Start-Sleep -Seconds 2
    try {
        $r = Invoke-WebRequest 'http://127.0.0.1:5285/api/health' -UseBasicParsing -TimeoutSec 5
        if ($r.StatusCode -eq 200) { $health = $r.Content; break }
    } catch { }
}
if (-not $health) {
    Fail 'API did not become healthy -- check C:\apibuild17\api-err.log (pending migrations first, per AGENTS.md).'
}
Write-Host "   $health" -ForegroundColor Green

# The SPA hash the server now serves vs the fresh dist -- must match.
$liveHash = if ((Get-Content (Join-Path $live 'wwwroot\index.html') -Raw) -match 'assets/index-[\w-]+\.js') { $Matches[0] } else { '?' }
$distHash = if ((Get-Content (Join-Path $dist 'index.html') -Raw) -match 'assets/index-[\w-]+\.js') { $Matches[0] } else { '?' }
if ($liveHash -ne $distHash) { Fail "wwwroot mismatch: live=$liveHash dist=$distHash" }
Write-Host "   SPA $liveHash == dist" -ForegroundColor Green

# Hand the watchdog its mutex back (or, if this process dies first, Windows
# releases it for us -- either way the self-healing loop comes back).
if ($watchdogParked) {
    try { $watchdogMutex.ReleaseMutex() } catch { }
}
$watchdogMutex.Dispose()
Write-Host '   watchdog resumed' -ForegroundColor DarkGray

Write-Host 'DEPLOY_LOCAL_OK' -ForegroundColor Green
