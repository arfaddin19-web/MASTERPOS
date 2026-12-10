<#
.SYNOPSIS
  Deploys the MasterPOS API (linux-x64, self-contained) to the cloud VPS and
  verifies /api/health -- the cloud counterpart of the legacy
  C:\apibuild17 robocopy flow (SAAS-ROADMAP Phase 2 / CI-CD deploy half).

.DESCRIPTION
  1. Builds the frontend (npx vite -> Api wwwroot) unless -SkipFrontend.
  2. Publishes MasterPOS.Api for linux-x64 into a temp dir, stripping
     appsettings.Local.json / appsettings.Development.json (the Local file
     holds THIS machine's secrets -- the VPS gets its config from
     /etc/masterpos/api.env + appsettings.Cloud.json, which STAYS).
  3. tars + scp's to the VPS, swaps /opt/masterpos/app atomically-ish
     (stop -> app.new -> keep one app.prev for rollback -> start).
  4. Polls http://127.0.0.1:5285/api/health until 200 and prints
     {status, mode, version} -- on failure it dumps the journal.

  Secrets NEVER travel through this script: Jwt/conn-string live in
  /etc/masterpos/api.env on the VPS (chmod 600), Mode comes from
  appsettings.Cloud.json via ASPNETCORE_ENVIRONMENT=Cloud.

.EXAMPLE
  .\deploy\deploy-cloud.ps1
  .\deploy\deploy-cloud.ps1 -SkipFrontend
#>
param(
    [string]$VpsHost = '163.47.151.148',
    [string]$VpsUser = 'mposvm',
    [string]$SshKey  = (Join-Path $env:USERPROFILE '.ssh\mposvps_ed25519'),
    [switch]$SkipFrontend
)

$ErrorActionPreference = 'Stop'
$repoRoot  = Split-Path -Parent $PSScriptRoot
$apiProj   = Join-Path $repoRoot 'backend\src\MasterPOS.Api\MasterPOS.Api.csproj'
$frontend  = Join-Path $repoRoot 'frontend'
$wwwroot   = Join-Path $repoRoot 'backend\src\MasterPOS.Api\wwwroot'
# Repo-local, APOSTROPHE-FREE staging dir. NEVER $env:TEMP on this machine:
# it lives under C:\Users\Arfad's\ and an apostrophe in the publish output
# path trips an MSBuild 8.0.424 bug (MSB3094: the Copy transform
# '<path>\%(RelativePath)' collapses to 1 destination). Verified: identical
# publish succeeds/fails purely on the output path.
$stageDir  = Join-Path $repoRoot '.deploy\cloudapp'
$tgz       = Join-Path $repoRoot '.deploy\masterpos-cloud.tgz'
$sshOpts   = @('-i', $SshKey, '-o', 'BatchMode=yes', '-o', 'StrictHostKeyChecking=accept-new', '-o', 'ConnectTimeout=15')

Write-Host '==> 1/5 Building the frontend...' -ForegroundColor Cyan
if ($SkipFrontend) {
    Write-Host '   (skipped: -SkipFrontend)'
} else {
    Push-Location $frontend
    & npx vite build
    if ($LASTEXITCODE -ne 0) { Pop-Location; throw 'vite build failed.' }
    Pop-Location
    if (Test-Path $wwwroot) { Remove-Item $wwwroot -Recurse -Force }
    New-Item -ItemType Directory -Path $wwwroot | Out-Null
    Copy-Item (Join-Path $frontend 'dist\*') $wwwroot -Recurse
}

Write-Host '==> 2/5 Publishing MasterPOS.Api (linux-x64, self-contained)...' -ForegroundColor Cyan
if (Test-Path $stageDir) { Remove-Item $stageDir -Recurse -Force }
& dotnet publish $apiProj -c Release -r linux-x64 --self-contained true -o $stageDir --nologo -v q
if ($LASTEXITCODE -ne 0) { throw 'dotnet publish failed.' }

# NEVER ship this machine's local config to the VPS (the source tree's
# appsettings.Local.json outranks even env vars in Program.cs). The Cloud
# template STAYS -- it is what makes the server read Deployment:Mode=Cloud.
foreach ($leak in @('appsettings.Local.json', 'appsettings.Development.json')) {
    $p = Join-Path $stageDir $leak
    if (Test-Path $p) { Remove-Item $p -Force; Write-Host "   stripped $leak" }
}
if (-not (Test-Path (Join-Path $stageDir 'appsettings.Cloud.json'))) {
    throw 'appsettings.Cloud.json missing from publish output -- the server would boot OnPrem!'
}

Write-Host '==> 3/5 Packing + uploading...' -ForegroundColor Cyan
# The Aqsa Kitchen marketing site ships INSIDE the app (wwwroot/site) so the
# cloud instance serves it same-origin: its js/config.js apiBase stays ''
# and no CORS entry is needed. Copy it into the staged publish right before
# packing, which covers both branches of step 1 (frontend rebuilt or skipped).
$siteSrc = Join-Path $repoRoot 'aqsa-kitchen'
if (Test-Path $siteSrc) {
    $siteDst = Join-Path $stageDir 'wwwroot\site'
    New-Item -ItemType Directory -Force -Path $siteDst | Out-Null
    Copy-Item (Join-Path $siteSrc '*') $siteDst -Recurse -Force
    Write-Host '   staged website -> wwwroot/site' -ForegroundColor DarkGray
}
if (Test-Path $tgz) { Remove-Item $tgz -Force }
& tar.exe -czf $tgz -C $stageDir .
if ($LASTEXITCODE -ne 0) { throw 'tar failed.' }
& scp.exe @sshOpts $tgz "${VpsUser}@${VpsHost}:/tmp/masterpos-cloud.tgz"
if ($LASTEXITCODE -ne 0) { throw 'scp failed.' }

Write-Host '==> 4/5 Swapping the app + restarting the service...' -ForegroundColor Cyan
$swap = @'
set -e
cd /opt/masterpos
rm -rf app.new
mkdir app.new
tar -xzf /tmp/masterpos-cloud.tgz -C app.new
chmod +x app.new/MasterPOS.Api
# Runtime state is NOT in the tar: product pictures (Data/) and license.dat
# live in the app dir. Carry them into the new tree BEFORE the swap (copy,
# not move -- app.prev must keep them for rollback) or the NEXT deploy's
# rm -rf app.prev silently destroys every uploaded picture. This exact bug
# wiped 42 uploaded product images on 11/24/2026 (files gone, DB rows left).
if [ -d app/Data ] && [ ! -e app.new/Data ]; then cp -a app/Data app.new/Data; fi
if [ -f app/license.dat ] && [ ! -e app.new/license.dat ]; then cp -a app/license.dat app.new/license.dat; fi
rm -rf app.prev
if [ -d app ]; then mv app app.prev; fi
mv app.new app
rm -f /tmp/masterpos-cloud.tgz
sudo systemctl restart masterpos-api
echo SWAPPED
'@
$swap | & ssh.exe @sshOpts "${VpsUser}@${VpsHost}" 'bash -s'
if ($LASTEXITCODE -ne 0) { throw 'remote swap failed.' }

Write-Host '==> 5/5 Waiting for /api/health...' -ForegroundColor Cyan
$health = $null
for ($i = 1; $i -le 30; $i++) {
    Start-Sleep -Seconds 2
    $out = & ssh.exe @sshOpts "${VpsUser}@${VpsHost}" "curl -fsS --max-time 5 http://127.0.0.1:5285/api/health 2>/dev/null || true"
    if ($out -match '"status"') { $health = ($out -join ''); break }
}
if (-not $health) {
    Write-Host 'HEALTH FAILED -- last journal lines:' -ForegroundColor Red
    & ssh.exe @sshOpts "${VpsUser}@${VpsHost}" 'sudo journalctl -u masterpos-api -n 40 --no-pager | tail -40'
    throw 'API never became healthy.'
}
Write-Host "   $health" -ForegroundColor Green
Write-Host 'DEPLOY_OK' -ForegroundColor Green
