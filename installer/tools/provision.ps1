# MasterPOS install-time provisioning -- runs on the CLIENT's PC during
# MasterPOS-Setup.exe (elevated, via Inno [Run]) after files are on disk.
#
# Does everything that used to be hand-done on-site:
#   1. Reuses the JWT signing key + cert password from an existing
#      appsettings.Local.json (upgrade-safe: doesn't sign out terminals or
#      invalidate the cert phones already trust), or generates fresh ones.
#   2. Discovers this box's LAN IPv4s + hostname.
#   3. Generates masterpos-lan.pfx (10y self-signed, SANs = each LAN IP +
#      hostname + localhost) ONLY when missing or when the SAN set changed.
#   4. Writes appsettings.Local.json (highest-priority config source -- see
#      Program.cs) with conn string, random JWT key, LAN-bound Server
#      urls/paths, CORS origins for every LAN reach path, PrintJobs, back-up
#      folder.
#   5. Opens Windows Firewall for TCP 5285 and 443 (idempotent by name).
#   6. Registers ONE hidden logon scheduled task "MasterPOS API Watchdog"
#      (a wscript/vbs launcher, window hidden -- no flashing), plus a
#      Startup-folder vbs copy. Both feed the same mutex-guarded watchdog
#      loop; the watchdog starts the API and restarts it if it dies.
#   7. (only with -Agent) Sets up the Phase 3 print agent: writes
#      agentsettings.json in %ProgramData%\MasterPOS\PrintAgent (the tray's
#      default config path), optionally exchanges the one-time enrollment
#      code for its token, and registers the "MasterPOS Print Agent" logon
#      task. A failed exchange only logs -- the tray's first-run wizard is
#      the retry path; provisioning never fails over it.
#
# Re-runnable: every step is idempotent, so re-running the installer over an
# existing 5285/443 install is a safe upgrade.

param(
    [string]$AppDir = "C:\MasterPOS",
    [string]$ConnString = "Server=localhost\SQLEXPRESS;Database=MasterPOS;Trusted_Connection=True;TrustServerCertificate=True;",
    # ESC/POS buzzer bytes fused to the FRONT of every slip
    # (PrintJobs:BuzzerCommandHex). This value lands in appsettings.Local.json,
    # which is the HIGHEST-priority config source -- so it OVERRIDES whatever
    # appsettings.json ships. The default is byte-for-byte the value every
    # install has shipped with so far; the canteen installer passes
    # -BuzzerHex 1B40 for its printer / top-gap test, and both must agree.
    [string]$BuzzerHex = "1B420300",
    # Phase 3 print agent (PRINT-AGENT-PROTOCOL 10.5): selected by the
    # installer's "print agent" task. Server URL + enrollment code come from
    # the installer's optional page; both blank = leave any existing agent
    # setup alone and just ensure the logon task matches the selection.
    [switch]$Agent,
    [string]$AgentServerUrl = "",
    [string]$AgentEnrollmentCode = ""
)

$ErrorActionPreference = "Stop"
$apiExe = Join-Path $AppDir "MasterPOS.Api.exe"
$localConfigPath = Join-Path $AppDir "appsettings.Local.json"
$pfxPath = Join-Path $AppDir "masterpos-lan.pfx"
$sanRecordPath = Join-Path $AppDir "san-record.txt"
$toolsDir = Join-Path $AppDir "tools"
$startupDir = [Environment]::GetFolderPath('Startup')

function Write-Log([string]$Msg) { Add-Content -LiteralPath (Join-Path $AppDir "install.log") -Value "[$(Get-Date -Format s)] $Msg" }

Write-Log "Provisioning: AppDir=$AppDir"

# ---- reuse/generate secrets --------------------------------------------
$signingKey = $null; $certPassword = $null
if (Test-Path $localConfigPath) {
    try {
        $existing = Get-Content $localConfigPath -Raw | ConvertFrom-Json
        $signingKey   = $existing.Jwt.SigningKey
        $certPassword = $existing.Server.CertPassword
        Write-Log "Reusing secrets from existing appsettings.Local.json."
    } catch { Write-Log "Existing Local config unreadable ($($_.Exception.Message)) -- will regenerate." }
}
if (-not $signingKey) {
    $signingKey = -join ((48..57) + (65..90) + (97..122) | Get-Random -Count 64 | ForEach-Object { [char]$_ })
    Write-Log "Generated fresh JWT signing key."
}
if (-not $certPassword) {
    $certPassword = -join ((48..57) + (65..90) + (97..122) | Get-Random -Count 24 | ForEach-Object { [char]$_ })
    Write-Log "Generated fresh cert password."
}

# ---- LAN IP discovery ----------------------------------------------------
$lanIps = @()
try {
    $lanIps = @(Get-NetIPAddress -AddressFamily IPv4 -ErrorAction Stop |
        Where-Object { $_.AddressState -eq 'Preferred' -and $_.IPAddress -notlike '127.*' -and $_.IPAddress -notlike '169.254.*' } |
        ForEach-Object { $_.IPAddress } | Sort-Object -Unique)
} catch { Write-Log "Get-NetIPAddress failed: $($_.Exception.Message)" }
$hostname = $env:COMPUTERNAME
if (-not $lanIps) { Write-Log "WARNING: no LAN IPv4 found -- LAN reach and CORS will be localhost-only." }
Write-Log "LAN IPs: $($lanIps -join ', '); host=$hostname"

# ---- HTTPS cert (regenerate only when SAN set changed) ------------------
# SANs via -DnsName (all become dNSName GeneralNames, including the LAN IPs).
# The {text}ip= SAN form is REJECTED by CertEnroll on Win10 22H2/Win11 --
# 0x80070057 "The parameter is incorrect" -- so plain ip= SANs cannot be
# produced with this cmdlet on current builds. Emitting IPs as dNSName
# entries matches the verified production masterpos-lan.pfx exactly.
$dnsNames = @('localhost', $hostname) + @($lanIps) | Sort-Object -Unique
$sanText = $dnsNames -join ','
$needCert = -not (Test-Path $pfxPath)
if (-not $needCert -and (Test-Path $sanRecordPath)) {
    $needCert = ((Get-Content $sanRecordPath -Raw).Trim() -ne $sanText)
}
if ($needCert) {
    Write-Log "Generating HTTPS cert (SAN dnsName entries: $sanText)..."
    $cert = New-SelfSignedCertificate `
        -Subject "CN=$hostname" `
        -DnsName $dnsNames `
        -CertStoreLocation Cert:\LocalMachine\My `
        -KeyExportPolicy Exportable -KeySpec KeyExchange `
        -KeyUsage DigitalSignature,KeyEncipherment `
        -NotAfter (Get-Date).AddYears(10) `
        -TextExtension @("2.5.29.37={text}1.3.6.1.5.5.7.3.1")
    $pwd = ConvertTo-SecureString -String $certPassword -AsPlainText -Force
    Export-PfxCertificate -Cert $cert -FilePath $pfxPath -Password $pwd -Force | Out-Null
    Remove-Item -LiteralPath "Cert:\LocalMachine\My\$($cert.Thumbprint)" -Force
    Set-Content -LiteralPath $sanRecordPath -Value $sanText -Encoding ascii
    Write-Log "Cert written to $pfxPath."
} else {
    Write-Log "Cert exists and matches current SAN set -- keeping masterpos-lan.pfx."
}

# ---- appsettings.Local.json (highest priority config source) ------------
$backupDir = Join-Path $AppDir "Backups"
New-Item -ItemType Directory -Path $backupDir -Force | Out-Null
# ---- backup folder ACL (the SQL SERVICE writes the .bak, not us) ---------
# BACKUP DATABASE executes inside the SQL Server process, so the file is
# created by the SQL service account -- on Express the virtual account
# NT SERVICE\MSSQL$<instance>. A folder under C:\ only grants Users
# read+execute, so without this grant every client "Backup Now" dies with OS
# error 5 (Access is denied) even though the directory exists. Grant Modify
# best-effort across the plausible identities (the installer runs elevated);
# a miss only logs, it never aborts provisioning. If the conn string points
# at a REMOTE SQL Server these local grants are moot but harmless -- the
# configured path is a local directory either way.
$eapPre = $ErrorActionPreference  # icacls reports unknown accounts on stderr;
$ErrorActionPreference = 'Continue'   # under Stop that would kill provisioning
$svcCandidates = @('NT SERVICE\MSSQLSERVER', 'NT AUTHORITY\NETWORK SERVICE')
if ($ConnString -match '(?:Server|Data Source)\s*=\s*[^;\\]+\\([^;]+)') {
    $svcCandidates = @('NT SERVICE\MSSQL$' + $Matches[1]) + $svcCandidates
}
$backupAclGranted = $false
foreach ($svc in $svcCandidates) {
    & icacls.exe $backupDir /grant "${svc}:(OI)(CI)M" /T /Q | Out-Null
    if ($LASTEXITCODE -eq 0) { Write-Log "Backup folder ACL: $svc granted Modify on $backupDir."; $backupAclGranted = $true }
}
$ErrorActionPreference = $eapPre
if (-not $backupAclGranted) {
    Write-Log "WARNING: no SQL service identity granted on $backupDir -- 'Backup Now' will fail with access denied until Modify is granted to the SQL service account by hand."
}
$origins = @(
    "http://localhost:5285",
    "https://localhost",
    "https://$hostname"
)
foreach ($ip in $lanIps) {
    $origins += "http://${ip}:5285"
    $origins += "https://${ip}"
}
$cfg = [ordered]@{
    ConnectionStrings = [ordered]@{ Default = $ConnString }
    Jwt               = [ordered]@{ SigningKey = $signingKey }
    Backup            = [ordered]@{ Directory = $backupDir }
    Server            = [ordered]@{
        Url          = "http://0.0.0.0:5285"
        HttpsUrl     = "https://0.0.0.0:443"
        CertPath     = "masterpos-lan.pfx"
        CertPassword = $certPassword
    }
    Cors              = [ordered]@{ AllowedOrigins = $origins }
    PrintJobs         = [ordered]@{ RetentionDays = 30; BuzzerCommandHex = $BuzzerHex }
}
$cfg | ConvertTo-Json -Depth 5 | Set-Content -LiteralPath $localConfigPath -Encoding utf8
Write-Log "appsettings.Local.json written."

# ---- Firewall -------------------------------------------------------------
foreach ($rule in @(
    @{ Name = "MasterPOS API 5285"; Port = 5285 },
    @{ Name = "MasterPOS HTTPS 443"; Port = 443 }
)) {
    netsh advfirewall firewall show rule name="$($rule.Name)" | Out-Null
    if ($LASTEXITCODE -ne 0) {
        netsh advfirewall firewall add rule name="$($rule.Name)" dir=in action=allow protocol=TCP localport=$($rule.Port) | Out-Null
        Write-Log "Firewall rule '$($rule.Name)' added."
    } else {
        Write-Log "Firewall rule '$($rule.Name)' already present."
    }
}

# ---- hidden watchdog launcher (vbs) + logon task + startup copy ---------
$vbsPath = Join-Path $toolsDir "start-watchdog.vbs"
# Use the canonical PowerShell 5.1 path (not the bare `powershell` command,
# which relies on PATH and on the System32\powershell.exe stub that some
# machines are missing). Bake in the real path at generation time --
# Wscript.Shell.Run does not reliably expand %SystemRoot% itself.
$psExe = Join-Path $env:windir "System32\WindowsPowerShell\v1.0\powershell.exe"
$vbs = @'
Set ws = CreateObject("Wscript.Shell")
ws.Run "____PS____ -NoProfile -ExecutionPolicy Bypass -WindowStyle Hidden -File ""__APPDIR__\tools\watchdog.ps1"" -AppDir ""__APPDIR__""", 0, False
'@
$vbs = $vbs.Replace("__APPDIR__", $AppDir).Replace("____PS____", $psExe)
New-Item -ItemType Directory -Path $toolsDir -Force | Out-Null
Set-Content -LiteralPath $vbsPath -Value $vbs -Encoding ascii
Write-Log "watchdog vbs launcher written."

schtasks /Create /F /TN "MasterPOS API Watchdog" /SC ONLOGON /RL LIMITED /TR "wscript.exe `"$vbsPath`"" | Out-Null
if ($LASTEXITCODE -eq 0) {
    Write-Log "Scheduled task 'MasterPOS API Watchdog' registered (logon, hidden)."
    # schtasks registers new tasks AC-only by default. On a laptop that is
    # unplugged the scheduler silently SKIPS every run, so the watchdog that
    # is supposed to revive a silently-dead API never runs -- the site stays
    # down until someone notices. Force it to run on battery too, and to
    # start after a missed run.
    try {
        $st = Get-ScheduledTask -TaskName "MasterPOS API Watchdog" -ErrorAction Stop
        $st.Settings.DisallowStartIfOnBatteries = $false
        $st.Settings.StopIfGoingOnBatteries = $false
        $st.Settings.StartWhenAvailable = $true
        Set-ScheduledTask -TaskName "MasterPOS API Watchdog" -Settings $st.Settings | Out-Null
        Write-Log "Watchdog task set to run on battery power (AC-only default would skip it)."
    } catch {
        Write-Log "WARNING: could not clear the AC-only flag on the watchdog task -- if this machine ever runs on battery the watchdog will be skipped."
    }
} else {
    Write-Log "WARNING: scheduled task registration failed -- startup-folder copy still covers it."
}
if ($startupDir) {
    Copy-Item -LiteralPath $vbsPath -Destination (Join-Path $startupDir "MasterPOS-API.vbs") -Force
    Write-Log "Startup-folder vbs copy placed."
}

# ---- Phase 3 print agent (only when the installer's task selected) ------
# Config lives in %ProgramData%\MasterPOS\PrintAgent\agentsettings.json --
# that is AgentConfig.DefaultPath in the tray app, so whatever is written
# here is exactly what the agent reads (and it survives app-dir reinstalls).
# Use plain http:// for an on-prem target (the API's :5285): the LAN cert
# is self-signed and BOTH this script and the tray's HttpClient validate
# certificates. Cloud targets carry a valid certificate, so https works.
if ($Agent) {
    $agentDir    = Join-Path $AppDir "agent"
    $agentExe    = Join-Path $agentDir "MasterPOS.PrintAgent.exe"
    $agentCfgDir = Join-Path $env:ProgramData "MasterPOS\PrintAgent"
    $agentCfgPath = Join-Path $agentCfgDir "agentsettings.json"

    if (-not (Test-Path $agentExe)) {
        Write-Log "WARNING: print agent task selected but $agentExe is missing -- agent setup skipped."
    } else {
        # Setting a MISSING property on a ConvertFrom-Json object throws
        # (and ErrorActionPreference=Stop would kill provisioning) -- this
        # adds-or-sets instead, so a partial config from any writer is fine.
        function Set-AgentProp($Obj, [string]$Name, $Value) {
            if ($Obj.PSObject.Properties.Name -contains $Name) { $Obj.$Name = $Value }
            else { $Obj | Add-Member -NotePropertyName $Name -NotePropertyValue $Value }
        }
        $agentCfg = $null
        if (Test-Path $agentCfgPath) {
            try { $agentCfg = Get-Content $agentCfgPath -Raw | ConvertFrom-Json } catch { $agentCfg = $null }
        }
        $agentUrl = $AgentServerUrl.Trim().TrimEnd('/')
        if ($agentUrl -match '"') { $agentUrl = $agentUrl.Replace('"', '') }   # never let input break the JSON/URI

        if ($null -eq $agentCfg) {
            if ($agentUrl -eq '') {
                # No URL and no existing config: leave it to the tray's
                # first-run wizard (it asks for URL + code itself).
                Write-Log "Print agent installed without a server URL -- the tray wizard will ask on first launch."
            } else {
                New-Item -ItemType Directory -Path $agentCfgDir -Force | Out-Null
                $agentCfg = [ordered]@{
                    serverUrl  = $agentUrl
                    token      = ""
                    deviceId   = [guid]::NewGuid().ToString()
                    agentName  = $env:COMPUTERNAME
                }
                Write-Log "agentsettings.json created (server=$agentUrl, device=$($agentCfg.deviceId))."
            }
        } elseif ($agentUrl -ne '' -and $agentCfg.serverUrl -ne $agentUrl) {
            # Upgrade with a NEW server address: update the URL but keep the
            # existing token/deviceId (same rule as the JWT key reuse above --
            # an upgrade never silently re-identifies the box).
            Set-AgentProp $agentCfg 'serverUrl' $agentUrl
            Write-Log "agentsettings.json serverUrl updated to $agentUrl (token/deviceId preserved)."
        }

        if ($null -ne $agentCfg) {
            if ([string]::IsNullOrWhiteSpace($agentCfg.deviceId)) { Set-AgentProp $agentCfg 'deviceId' ([guid]::NewGuid().ToString()) }
            if ([string]::IsNullOrWhiteSpace($agentCfg.agentName)) { Set-AgentProp $agentCfg 'agentName' $env:COMPUTERNAME }

            # One-time enrollment code -> agent token (protocol 4.2). Failure
            # is a WARNING, never fatal: the tray wizard re-asks, and a shop
            # with LocalQueue doesn't need the agent at all.
            if (-not [string]::IsNullOrWhiteSpace($AgentEnrollmentCode) -and -not [string]::IsNullOrWhiteSpace($agentCfg.serverUrl)) {
                try {
                    $enrollBody = @{
                        code     = $AgentEnrollmentCode.Trim()
                        deviceId = $agentCfg.deviceId
                        name     = $agentCfg.agentName
                        version  = "1.0.0"
                    } | ConvertTo-Json
                    $enroll = Invoke-RestMethod -Method Post `
                        -Uri "$($agentCfg.serverUrl)/api/print/agent/enroll" `
                        -Body $enrollBody -ContentType "application/json" -TimeoutSec 30
                    Set-AgentProp $agentCfg 'token' $enroll.token
                    Write-Log "Print agent enrolled (agentId=$($enroll.agentId), expires=$($enroll.expiresAtUtc))."
                } catch {
                    Write-Log "WARNING: print agent enrollment failed ($($_.Exception.Message)) -- the tray wizard can retry with a fresh code."
                }
            }

            New-Item -ItemType Directory -Path $agentCfgDir -Force | Out-Null
            $agentCfg | ConvertTo-Json -Depth 3 | Set-Content -LiteralPath $agentCfgPath -Encoding utf8
            Write-Log "agentsettings.json written to $agentCfgPath."

            # Logon task: the agent is a WinForms tray app (no console), so
            # it runs directly -- no vbs wrapper like the watchdog needs.
            schtasks /Create /F /TN "MasterPOS Print Agent" /SC ONLOGON /RL LIMITED /TR "`"$agentExe`"" | Out-Null
            if ($LASTEXITCODE -eq 0) {
                Write-Log "Scheduled task 'MasterPOS Print Agent' registered (logon)."
                # Same battery fix as the watchdog: schtasks defaults to
                # AC-only, which silently skips a laptop logon on battery.
                try {
                    $stAgent = Get-ScheduledTask -TaskName "MasterPOS Print Agent" -ErrorAction Stop
                    $stAgent.Settings.DisallowStartIfOnBatteries = $false
                    $stAgent.Settings.StopIfGoingOnBatteries = $false
                    $stAgent.Settings.StartWhenAvailable = $true
                    Set-ScheduledTask -TaskName "MasterPOS Print Agent" -Settings $stAgent.Settings | Out-Null
                    Write-Log "Agent task set to run on battery power."
                } catch {
                    Write-Log "WARNING: could not clear the AC-only flag on the agent task."
                }
            } else {
                Write-Log "WARNING: agent task registration failed -- launch '$agentExe' manually to start it."
            }
        }
    }
} else {
    Write-Log "Print agent task not selected -- any existing agent setup left untouched."
}

Write-Log "Provisioning complete."
exit 0