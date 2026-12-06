# cutover-print.ps1 -- D3 "enroll first, then flip" (docs/PARITY-PLAN.md).
#
# The LAST step of an install/upgrade, run by MasterPOS.iss AFTER
# start-watchdog.ps1 has brought the API back up.
#
# Why it cannot live in provision.ps1: PrepareToInstall taskkills
# MasterPOS.Api.exe and drops maintenance.flag (which the watchdog honours),
# and provision.ps1 runs while the API is deliberately DOWN -- so its
# Invoke-RestMethod to /api/print/agent/enroll has no server to talk to and
# can only ever log a WARNING. Everything that needs a live API happens here.
#
# What it does, in order -- and it flips PrintJobs:Mode only when EVERY link
# holds:
#
#   1. the API answers /api/health
#   2. we hold an agent token (already stored, or exchanged from
#      -AgentEnrollmentCode)
#   3. the agent PROCESS is running (started here if it was not)
#   4. pre-flip  POST /api/print/agent/jobs -> 409 "drains locally"
#         proves the token authenticates and the mode really is LocalQueue
#   5. write PrintJobs:Mode = CloudRelay, restart the API
#   6. post-flip POST .../jobs -> 200 { jobs: [] }
#         proves token + X-Device-Id + device binding + the CloudRelay lease
#         route all check out for THIS agent (the 409 in step 4 short-circuits
#         before those checks, so they can only be proven after the flip)
#
# Any failure at any step leaves PrintJobs:Mode alone -- the in-process
# drainer keeps working, which is the whole point: an installer must never
# leave a client with dead printers and nobody on site to notice. A failure
# AFTER the flip (step 6) rolls the config back to LocalQueue and restarts
# again. Everything is written to {AppDir}\install.log.
#
# The HTTP/health/agent seams are injectable so Temp\opencode\cutover-test.ps1
# can drive every branch of this table without a real API, a real agent or a
# real printer. Defaults below call the real things; the installer passes
# none of them.

[CmdletBinding()]
param(
    [string]$AppDir = "C:\MasterPOS",
    # Accepted so MasterPOS.iss can pass {code:GetAgentParams} verbatim to
    # BOTH provision.ps1 and this script. Informational only: the real
    # "is there an agent?" test below is agentsettings.json, because an
    # upgrade may have installed one on an earlier run when the task page
    # never appeared this time.
    [switch]$Agent,
    [string]$AgentServerUrl = "",
    [string]$AgentEnrollmentCode = "",
    # Test seam: the real agent config path. Left empty in production.
    [string]$AgentConfigPath = "",
    # Test seams. $null = use the real implementation.
    [scriptblock]$HealthCheck = $null,
    [scriptblock]$LeaseProbe = $null,
    [scriptblock]$Enroll = $null,
    [scriptblock]$EnsureAgentRunning = $null,
    [scriptblock]$RestartApi = $null
)

$ErrorActionPreference = 'Stop'

$script:LogPath = Join-Path $AppDir "install.log"
$script:LocalConfigPath = Join-Path $AppDir "appsettings.Local.json"
$script:HealthUrl = "http://127.0.0.1:5285/api/health"
$script:LeaseUrl = "http://127.0.0.1:5285/api/print/agent/jobs"
if ([string]::IsNullOrWhiteSpace($AgentConfigPath)) {
    $AgentConfigPath = Join-Path $env:ProgramData "MasterPOS\PrintAgent\agentsettings.json"
}

function Write-Log([string]$Msg) {
    Add-Content -LiteralPath $script:LogPath -Value "[$(Get-Date -Format s)] $Msg" -ErrorAction SilentlyContinue
}

# Setting a MISSING property on a ConvertFrom-Json object throws (and
# $ErrorActionPreference=Stop would kill the script) -- this adds-or-sets.
function Set-Prop($Obj, [string]$Name, $Value) {
    if ($Obj.PSObject.Properties.Name -contains $Name) { $Obj.$Name = $Value }
    else { $Obj | Add-Member -NotePropertyName $Name -NotePropertyValue $Value }
}

function Read-JsonFile([string]$Path) {
    if ([string]::IsNullOrWhiteSpace($Path) -or -not (Test-Path $Path)) { return $null }
    try { return Get-Content $Path -Raw | ConvertFrom-Json } catch { return $null }
}

# ---- real seam implementations ------------------------------------------

function Get-RealHealth {
    try {
        $r = Invoke-WebRequest -Uri $script:HealthUrl -UseBasicParsing -TimeoutSec 5
        return ($r.StatusCode -eq 200)
    } catch { return $false }
}

# POST as JSON and report the status WITHOUT throwing on a 4xx/5xx --
# PowerShell 5.1's Invoke-WebRequest throws on those, and the status code is
# the entire signal this script reads (409 vs 200 vs 401).
function Invoke-JsonPost([string]$Uri, [string]$Body, [hashtable]$Headers) {
    try {
        $r = Invoke-WebRequest -Uri $Uri -Method Post -Body $Body `
            -ContentType "application/json" -Headers $Headers `
            -UseBasicParsing -TimeoutSec 30
        return [pscustomobject]@{ Status = [int]$r.StatusCode; Body = $r.Content }
    } catch {
        $resp = $_.Exception.Response
        if ($null -eq $resp) { return [pscustomobject]@{ Status = 0; Body = $_.Exception.Message } }
        $text = ""
        try {
            $stream = $resp.GetResponseStream()
            if ($null -ne $stream) {
                $stream.Position = 0
                $reader = New-Object System.IO.StreamReader($stream)
                $text = $reader.ReadToEnd()
                $reader.Close()
            }
        } catch { $text = "" }
        return [pscustomobject]@{ Status = [int]$resp.StatusCode; Body = $text }
    }
}

function Get-RealLease {
    param([string]$Token, [string]$DeviceId, [string]$ServerUrl)
    $base = if ([string]::IsNullOrWhiteSpace($ServerUrl)) { "http://127.0.0.1:5285" } else { $ServerUrl.TrimEnd('/') }
    $body = @{ waitSeconds = 1; printers = @(); version = "1.0.0" } | ConvertTo-Json -Depth 4
    return Invoke-JsonPost -Uri "$base/api/print/agent/jobs" -Body $body -Headers @{
        "Authorization"   = "Bearer $Token"
        "X-Device-Id"     = $DeviceId
    }
}

function Get-RealEnroll {
    param([string]$ServerUrl, [string]$Code, [string]$DeviceId, [string]$Name)
    $base = $ServerUrl.TrimEnd('/')
    $body = @{ code = $Code; deviceId = $DeviceId; name = $Name; version = "1.0.0" } | ConvertTo-Json -Depth 4
    return Invoke-JsonPost -Uri "$base/api/print/agent/enroll" -Body $body -Headers @{}
}

function Test-RealAgentRunning {
    return (@(Get-Process -Name "MasterPOS.PrintAgent" -ErrorAction SilentlyContinue).Count -gt 0)
}

function Start-RealAgent {
    # Registered by provision.ps1. ONLOGON does not fire mid-session, so an
    # install has to ask the scheduler to start it now.
    schtasks /Run /TN "MasterPOS Print Agent" 2>&1 | Out-Null
    for ($i = 0; $i -lt 20; $i++) {
        if (Test-RealAgentRunning) { return $true }
        Start-Sleep -Seconds 1
    }
    return (Test-RealAgentRunning)
}

function Restart-RealApi {
    # The watchdog (launched moments ago by start-watchdog.ps1) revives the
    # API within its 10s loop -- let IT do the restart so there is only ever
    # one supervisor. Start it ourselves only if the watchdog is not there.
    Get-Process -Name "MasterPOS.Api" -ErrorAction SilentlyContinue | Stop-Process -Force -ErrorAction SilentlyContinue
    $healthy = $false
    for ($i = 0; $i -lt 45; $i++) {
        Start-Sleep -Seconds 2
        if (Get-RealHealth) { $healthy = $true; break }
    }
    if (-not $healthy) {
        Write-Log "watchdog did not revive the API within 90s -- starting MasterPOS.Api.exe directly."
        $env:ASPNETCORE_ENVIRONMENT = "Production"
        Start-Process -FilePath (Join-Path $AppDir "MasterPOS.Api.exe") `
            -WorkingDirectory $AppDir -WindowStyle Hidden | Out-Null
        for ($i = 0; $i -lt 30; $i++) {
            Start-Sleep -Seconds 2
            if (Get-RealHealth) { $healthy = $true; break }
        }
    }
    return $healthy
}

# ---- config --------------------------------------------------------------

function Get-PrintMode([string]$Path) {
    $cfg = Read-JsonFile $Path
    if ($null -eq $cfg) { return $null }
    if ($null -eq $cfg.PrintJobs) { return $null }
    if ($null -eq $cfg.PrintJobs.Mode) { return $null }
    return [string]$cfg.PrintJobs.Mode
}

function Set-PrintMode([string]$Path, [string]$Mode) {
    $cfg = Read-JsonFile $Path
    if ($null -eq $cfg) { throw "appsettings.Local.json is missing or unreadable -- cannot change PrintJobs:Mode." }
    if ($null -eq $cfg.PrintJobs) {
        $cfg | Add-Member -NotePropertyName PrintJobs -NotePropertyValue ([pscustomobject]@{})
    }
    Set-Prop $cfg.PrintJobs 'Mode' $Mode
    # Depth 10: Cors.AllowedOrigins and friends must survive the round trip.
    $cfg | ConvertTo-Json -Depth 10 | Set-Content -LiteralPath $Path -Encoding utf8
}

# ---- the decision table --------------------------------------------------

function Invoke-PrintCutover {
    # 1. Nothing to do without an agent.
    $agentCfg = Read-JsonFile $AgentConfigPath
    if ($null -eq $agentCfg -and [string]::IsNullOrWhiteSpace($AgentEnrollmentCode)) {
        Write-Log "Print cutover: no print agent configured and no enrollment code -- PrintJobs:Mode left as the local drainer."
        return "skipped-no-agent"
    }
    if ($null -eq $agentCfg) {
        Write-Log "Print cutover: an enrollment code was given but there is no agentsettings.json (provision did not write one) -- PrintJobs:Mode left unchanged."
        return "skipped-no-agent"
    }

    # 2. Cloud never drains locally anyway (Program.cs hard-overrides) --
    # flipping here would be meaningless.
    $deployMode = $null
    $appCfg = Read-JsonFile (Join-Path $AppDir "appsettings.json")
    if ($null -ne $appCfg -and $null -ne $appCfg.Deployment) { $deployMode = [string]$appCfg.Deployment.Mode }
    if ($deployMode -eq "Cloud") {
        Write-Log "Print cutover: Deployment:Mode = Cloud (already CloudRelay) -- nothing to flip."
        return "skipped-cloud"
    }

    # 3. The API must be up; it is started by start-watchdog.ps1 just before
    #    this script runs, but give it room to boot.
    $healthy = $false
    if ($HealthCheck) { $healthy = [bool](& $HealthCheck) }
    else {
        for ($i = 0; $i -lt 45 -and -not $healthy; $i++) {
            $healthy = Get-RealHealth
            if (-not $healthy) { Start-Sleep -Seconds 2 }
        }
    }
    if (-not $healthy) {
        Write-Log "Print cutover: API never answered /api/health -- PrintJobs:Mode left as the local drainer."
        return "skipped-api-down"
    }

    # 4. Already relayed? Idempotent.
    $before = Get-PrintMode $script:LocalConfigPath
    if ($before -eq "CloudRelay") {
        Write-Log "Print cutover: PrintJobs:Mode is already CloudRelay -- nothing to do."
        return "already-relay"
    }

    # 5. A token: the stored one, or a fresh exchange.
    # NOTE the local is $enrollResp, NOT $enroll: PowerShell variables are
    # case-insensitive, so a local named $enroll would silently overwrite the
    # $Enroll seam parameter above and every run would fall through to the
    # real HTTP call (found by cutover-test.ps1 case 11: status 401 from the
    # live API when the seam said 200).
    $serverUrl = $AgentServerUrl
    if ([string]::IsNullOrWhiteSpace($serverUrl)) { $serverUrl = [string]$agentCfg.serverUrl }
    $deviceId  = [string]$agentCfg.deviceId
    $token     = [string]$agentCfg.token

    if ([string]::IsNullOrWhiteSpace($token) -and -not [string]::IsNullOrWhiteSpace($AgentEnrollmentCode)) {
        $enrollResp = $null
        if ($Enroll) { $enrollResp = & $Enroll $serverUrl $AgentEnrollmentCode $deviceId ([string]$agentCfg.agentName) }
        else { $enrollResp = Get-RealEnroll -ServerUrl $serverUrl -Code $AgentEnrollmentCode -DeviceId $deviceId -Name ([string]$agentCfg.agentName) }
        if ($null -ne $enrollResp -and $enrollResp.Status -eq 200 -and $enrollResp.Body) {
            try { $token = ($enrollResp.Body | ConvertFrom-Json).token } catch { $token = $null }
        }
        if (-not [string]::IsNullOrWhiteSpace($token)) {
            Set-Prop $agentCfg 'token' $token
            $agentCfg | ConvertTo-Json -Depth 3 | Set-Content -LiteralPath $AgentConfigPath -Encoding utf8
            Write-Log "Print cutover: agent enrolled (token stored in $AgentConfigPath)."
        } else {
            $enrollStatus = if ($null -eq $enrollResp) { "no response" } else { [string]$enrollResp.Status }
            Write-Log "Print cutover: enrollment with the supplied code failed (status $enrollStatus) -- PrintJobs:Mode left as the local drainer."
            return "skipped-enroll-failed"
        }
    }

    if ([string]::IsNullOrWhiteSpace($token)) {
        Write-Log "Print cutover: no agent token (never enrolled, and no code supplied) -- PrintJobs:Mode left as the local drainer."
        return "skipped-no-token"
    }

    # 6. The agent must actually be running: a mode with no agent behind it is
    #    exactly the dead-printer outcome D3 exists to prevent.
    $running = $false
    if ($EnsureAgentRunning) { $running = [bool](& $EnsureAgentRunning) }
    else {
        $running = Test-RealAgentRunning
        if (-not $running) { $running = Start-RealAgent }
    }
    if (-not $running) {
        Write-Log "Print cutover: the print agent process is not running (started it and it still did not come up) -- PrintJobs:Mode left as the local drainer."
        return "skipped-agent-not-running"
    }

    # 7. Pre-flip probe: 409 is the expected, CORRECT answer here.
    $pre = $null
    if ($LeaseProbe) { $pre = & $LeaseProbe $token $deviceId $serverUrl }
    else { $pre = Get-RealLease -Token $token -DeviceId $deviceId -ServerUrl $serverUrl }

    if ($null -eq $pre -or $pre.Status -eq 0) {
        Write-Log "Print cutover: could not reach the lease endpoint ($($pre.Body)) -- PrintJobs:Mode left as the local drainer."
        return "skipped-unreachable"
    }
    if ($pre.Status -eq 401 -or $pre.Status -eq 403) {
        Write-Log "Print cutover: the agent token was rejected (HTTP $($pre.Status)) -- PrintJobs:Mode left as the local drainer. Mint a fresh code and re-run the installer, or re-enroll from the tray wizard."
        return "skipped-token-rejected"
    }
    if ($pre.Status -ne 409) {
        # Not local (or not what we expected) -- do not touch a mode we do not
        # fully understand.
        Write-Log "Print cutover: pre-flip lease probe returned HTTP $($pre.Status) instead of the expected 409 -- PrintJobs:Mode left unchanged."
        return "skipped-unexpected"
    }

    # 8. FLIP.
    Set-PrintMode $script:LocalConfigPath "CloudRelay"
    Write-Log "Print cutover: PrintJobs:Mode = CloudRelay written -- restarting the API to pick it up."

    $restarted = $false
    if ($RestartApi) { $restarted = [bool](& $RestartApi) }
    else { $restarted = Restart-RealApi }
    if (-not $restarted) {
        Set-PrintMode $script:LocalConfigPath "LocalQueue"
        Write-Log "Print cutover: the API did not come back after the flip -- PrintJobs:Mode ROLLED BACK to LocalQueue. Check {AppDir}\api-err.log."
        return "rolled-back-restart-failed"
    }

    # 9. Verify. 200 + a jobs array means token, X-Device-Id, the device
    #    binding and the CloudRelay lease route ALL accepted this agent.
    $post = $null
    if ($LeaseProbe) { $post = & $LeaseProbe $token $deviceId $serverUrl }
    else { $post = Get-RealLease -Token $token -DeviceId $deviceId -ServerUrl $serverUrl }

    if ($null -ne $post -and $post.Status -ge 200 -and $post.Status -lt 300) {
        Write-Log "Print cutover: LEASE VERIFIED (HTTP $($post.Status)) -- the agent now drains the print queue. Cutover complete."
        return "flipped"
    }

    $postStatus = if ($null -eq $post) { "no response" } else { "HTTP $($post.Status)" }
    Set-PrintMode $script:LocalConfigPath "LocalQueue"
    Write-Log "Print cutover: post-flip verification failed ($postStatus) -- PrintJobs:Mode ROLLED BACK to LocalQueue and the API restarted again. Printing stays on the local drainer; see install.log for the reason."
    if ($RestartApi) { & $RestartApi | Out-Null } else { Restart-RealApi | Out-Null }
    return "rolled-back-verify-failed"
}

# Never let a probe take the installer down with it: every branch above has
# already logged its own reason, and "did not flip" is always safe.
try {
    $result = Invoke-PrintCutover
    Write-Log "Print cutover result: $result"
} catch {
    Write-Log "Print cutover: unexpected error ($($_.Exception.Message)) -- PrintJobs:Mode left as it was."
    $result = "error"
}
exit 0
