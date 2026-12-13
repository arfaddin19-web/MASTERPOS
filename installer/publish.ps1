<#
.SYNOPSIS
  Builds a self-contained MasterPOS release, staged and ready for
  MasterPOS.iss to compile into MasterPOS-Setup.exe.

.DESCRIPTION
  Run this on a Windows machine with the .NET 8 SDK and Node.js 18+
  installed — the machine you build releases on, NOT the client's PC (the
  client's PC needs neither .NET nor Node; the whole point of a
  self-contained publish is that the published .exe carries the .NET
  runtime it needs with it).

  It:
    1. Builds the frontend (`npx vite build` -- plain `npm run build` runs
       `tsc -b` which still has a pre-existing baseline error on 5 report
       tabs; vite alone is the blessed path) and copies the result into
       MasterPOS.Api's wwwroot, so the published API serves the UI itself
       on the same port -- one process, one port, nothing else to run.
       The Aqsa Kitchen marketing site (aqsa-kitchen) is copied in as
       wwwroot\site for the same reason: served by this API, its ordering
       calls are same-origin and need no CORS.
    2. Publishes MasterPOS.Api, MasterPOS.Migrator and the Phase 3 print
       agent (MasterPOS.PrintAgent, tray app) as self-contained win-x64
       executables under installer\stage\.
    3. Copies installer\tools\* (provision.ps1, watchdog.ps1) and
       CONFIGURATION-GUIDE.md into stage\ so the Inno script can bundle
       them.

  After this finishes, compile installer\MasterPOS.iss with Inno Setup 6
  (ISCC.exe). That produces installer\Output\MasterPOS-Setup.exe — the one
  file you hand to a client (or run on a test PC first). See
  installer\README.md for the full picture, including what the installer
  does and doesn't automate around SQL Server.

.PARAMETER Configuration
  Release (default) or Debug.

.PARAMETER Edition
  pos (default), hotel or canteen -- which frontend edition to build into
  wwwroot. The backend/migrator/agent staging is identical for all three;
  only `npx vite build --mode <edition>` differs (pos builds plain, which is
  the blessed path -- `npm run build` runs `tsc -b` with its pre-existing
  baseline errors). Compile the matching Inno script afterwards:
  MasterPOS.iss / MasterPOS-Hotel.iss / MasterPOS-Canteen.iss.
#>
param(
    [string]$Configuration = "Release",
    [ValidateSet("pos", "hotel", "canteen")]
    [string]$Edition = "pos"
)

$ErrorActionPreference = "Stop"
$repoRoot = Split-Path -Parent $PSScriptRoot
$frontend = Join-Path $repoRoot "frontend"
$backend = Join-Path $repoRoot "backend"
$apiProject = Join-Path $backend "src\MasterPOS.Api\MasterPOS.Api.csproj"
$migratorProject = Join-Path $backend "src\MasterPOS.Migrator\MasterPOS.Migrator.csproj"
$agentProject = Join-Path $backend "src\MasterPOS.PrintAgent\MasterPOS.PrintAgent.csproj"
$wwwroot = Join-Path $backend "src\MasterPOS.Api\wwwroot"
$stage = Join-Path $PSScriptRoot "stage"

Write-Host "==> 1/6 Building the frontend ($Edition edition)..." -ForegroundColor Cyan
Push-Location $frontend
if ($Edition -eq "pos") {
    & npx vite build
} else {
    & npx vite build --mode $Edition
}
if ($LASTEXITCODE -ne 0) { Pop-Location; throw "vite build failed." }
Pop-Location

Write-Host "==> 2/6 Copying the frontend build into wwwroot..." -ForegroundColor Cyan
if (Test-Path $wwwroot) { Remove-Item $wwwroot -Recurse -Force }
New-Item -ItemType Directory -Path $wwwroot | Out-Null
Copy-Item (Join-Path $frontend "dist\*") $wwwroot -Recurse

# Aqsa Kitchen site -> wwwroot\site (served same-origin by this API, so its
# js/config.js apiBase stays '' and no CORS entry is ever needed).
$siteSource = Join-Path $repoRoot "aqsa-kitchen"
if (Test-Path $siteSource) {
    Copy-Item $siteSource (Join-Path $wwwroot "site") -Recurse -Force
    Write-Host "   website -> wwwroot\site" -ForegroundColor DarkGray
}

Write-Host "==> 3/6 Publishing MasterPOS.Api (self-contained win-x64)..." -ForegroundColor Cyan
$apiOut = Join-Path $stage "api"
if (Test-Path $apiOut) { Remove-Item $apiOut -Recurse -Force }
dotnet publish $apiProject -c $Configuration -r win-x64 --self-contained true -o $apiOut
if ($LASTEXITCODE -ne 0) { throw "Publishing MasterPOS.Api failed." }

# The publish output carries appsettings.Local.json + appsettings.Development.json
# from the source tree. NEITHER may ship in the installer: the Local file holds
# THIS dev machine's real connection string / JWT / cert password (the installer's
# provision.ps1 generates a fresh Local file per client install), and the
# Development file would let the API fall back to dev behavior. Only the
# committed template (appsettings.json) is the right thing bundled.
# appsettings.Cloud.json goes too: it is inert without ASPNETCORE_ENVIRONMENT=Cloud
# (so an on-prem install could never load it), but a "Cloud" config sitting next to
# appsettings.Local.json invites on-site confusion about which file the install uses --
# and the cloud path ships it through its own publish, never through this installer.
foreach ($leak in @("appsettings.Local.json", "appsettings.Development.json", "appsettings.Cloud.json")) {
    $p = Join-Path $apiOut $leak
    if (Test-Path $p) { Remove-Item $p -Force; Write-Host "   removed staged $leak (must not ship)." }
}

Write-Host "==> 4/6 Publishing MasterPOS.Migrator (self-contained win-x64)..." -ForegroundColor Cyan
$migratorOut = Join-Path $stage "migrator"
if (Test-Path $migratorOut) { Remove-Item $migratorOut -Recurse -Force }
dotnet publish $migratorProject -c $Configuration -r win-x64 --self-contained true -o $migratorOut
if ($LASTEXITCODE -ne 0) { throw "Publishing MasterPOS.Migrator failed." }

# Phase 3 print agent (PRINT-AGENT-PROTOCOL 10.1): the tray app that pulls
# jobs from a REMOTE/cloud MasterPOS server. Self-contained like the API --
# the shop box that runs it has no guaranteed .NET Desktop Runtime. It
# carries no appsettings and no secrets of its own: agentsettings.json is
# written per-install by provision.ps1 (or by the tray's first-run wizard),
# so there is nothing leaky to strip from this output.
Write-Host "==> 5/6 Publishing MasterPOS.PrintAgent (self-contained win-x64)..." -ForegroundColor Cyan
$agentOut = Join-Path $stage "agent"
if (Test-Path $agentOut) { Remove-Item $agentOut -Recurse -Force }
dotnet publish $agentProject -c $Configuration -r win-x64 --self-contained true -o $agentOut
if ($LASTEXITCODE -ne 0) { throw "Publishing MasterPOS.PrintAgent failed." }

Write-Host "==> 6/6 Copying tools + config guide into stage..." -ForegroundColor Cyan
$toolsOut = Join-Path $stage "tools"
if (Test-Path $toolsOut) { Remove-Item $toolsOut -Recurse -Force }
New-Item -ItemType Directory -Path $toolsOut | Out-Null
Copy-Item (Join-Path $PSScriptRoot "tools\*") $toolsOut -Recurse
Copy-Item (Join-Path $PSScriptRoot "CONFIGURATION-GUIDE.md") $stage -Force

Write-Host ""
Write-Host "Done. Staged at $stage (edition: $Edition)" -ForegroundColor Green
$iss = if ($Edition -eq "hotel") { "MasterPOS-Hotel.iss" } elseif ($Edition -eq "canteen") { "MasterPOS-Canteen.iss" } else { "MasterPOS.iss" }
Write-Host "Next: ISCC.exe $iss (or open it in the Inno Setup Compiler)." -ForegroundColor Green