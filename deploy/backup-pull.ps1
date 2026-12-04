<#
.SYNOPSIS
  Pulls the VPS's nightly database backups to this machine (off-box copy —
  the VPS keeps 7 days on its own disk; this keeps 30 days HERE, so a VPS
  disk loss is no longer total data loss). Runs daily via Task Scheduler
  ("MasterPOS VPS Backup Pull", 09:15 local — after the VPS's 02:30 UTC
  backup). Upgrade path when an S3/minio endpoint exists: swap the scp for
  an aws s3 sync (see docs/CLOUD-RUNBOOK.md).
#>
param(
    [string]$VpsHost = '163.47.151.148',
    [string]$VpsUser = 'mposvm',
    [string]$SshKey  = (Join-Path $env:USERPROFILE '.ssh\mposvps_ed25519'),
    [string]$LocalDir = 'C:\MASTERPOS\.deploy\vps-backups'
)

$ErrorActionPreference = 'Stop'
$log = 'C:\MASTERPOS\.deploy\backup-pull.log'
function Log([string]$m) { Add-Content -LiteralPath $log -Value "[$(Get-Date -Format s)] $m" }

New-Item -ItemType Directory -Path $LocalDir -Force | Out-Null
$sshOpts = @('-i', $SshKey, '-o', 'BatchMode=yes', '-o', 'ConnectTimeout=15')

try {
    $remote = & ssh.exe @sshOpts "${VpsUser}@${VpsHost}" "ls -1 /opt/masterpos/backups/ 2>/dev/null" 2>$null
    $remote = @($remote | Where-Object { $_ -match '^MasterPOS_.*\.bak$' })
    if (-not $remote) { throw 'no remote backups listed (is the VPS backup cron working?)' }

    $pulled = 0
    foreach ($name in $remote) {
        $local = Join-Path $LocalDir $name
        if (-not (Test-Path $local)) {
            & scp.exe @sshOpts "${VpsUser}@${VpsHost}:/opt/masterpos/backups/$name" $local
            if ($LASTEXITCODE -ne 0) { throw "scp failed for $name" }
            $pulled++
        }
    }

    # 30-day retention on the local copies.
    Get-ChildItem $LocalDir -Filter 'MasterPOS_*.bak' |
        Where-Object { $_.LastWriteTime -lt (Get-Date).AddDays(-30) } |
        Remove-Item -Force

    $total = [Math]::Round((Get-ChildItem $LocalDir -Filter '*.bak' | Measure-Object Length -Sum).Sum / 1MB, 1)
    Log "pulled=$pulled remote=$($remote.Count) localTotalMB=$total"
    exit 0
} catch {
    Log "FAILED: $($_.Exception.Message)"
    exit 1
}
