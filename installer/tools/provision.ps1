# MasterPOS install-time provisioning -- runs on the CLIENT's PC during
# MasterPOS-Setup.exe (elevated, via Inno [Run]) after files are on disk.
#
# Does everything that used to be hand-done on-site:
#   1. Reuses the JWT signing key + cert password from an existing
#      appsettings.Local.json (upgrade-safe: doesn't sign out terminals or
#      invalidate the cert phones already trust), or generates fresh ones.
#   2. Discovers this box's LAN IPv4s + hostname.
#   3. Generates masterpos-lan.pfx (10y, SANs = each LAN IP + hostname +
#      localhost). SELF-SIGNED by default -- a phone accepts it with one
#      tap-through and nothing gets installed on it. Pass -UsePrivateCa to
#      sign it with an installer-managed private root instead (exported as
#      masterpos-root-ca.cer for hand-out to phones that should see no
#      warning at all). Regenerated only when missing or when the SAN set
#      changed.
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
    # D5 (docs/PARITY-PLAN.md): OPT IN to the installer-managed private CA so
    # phones see a warning-free connection instead of a self-signed
    # interstitial ("Advanced -> Proceed"). Off by default: pushing a CA
    # profile onto every phone (plus the iOS Certificate-Trust-Settings toggle)
    # is MORE friction than one tap-through, and it is a chore redone on every
    # device the client ever buys.
    #
    # NOT a Play Store shortcut -- store distribution wants a publicly trusted
    # cert, and Android apps targeting API 30+ ignore user-installed CAs
    # unless the app opts in. Opt in for a warning-free LAN, full stop.
    #
    # It reissues even when the SAN set did not change, and never runs
    # implicitly. After it runs, EVERY device must be given
    # masterpos-root-ca.cer:
    #   Android  -> Settings > Security > Install a certificate > CA certificate
    #   iOS      -> AirDrop/open the .cer, then Settings > General > About >
    #               Certificate Trust Settings > enable full trust
    [switch]$UsePrivateCa,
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
# PrintJobs (notably PrintJobs:Mode) is ALSO carried forward. This block
# rebuilds the whole file, so anything not read here is silently reset --
# and resetting Mode would undo a cutover-print.ps1 flip (or a deliberate
# print-server CloudRelay) the next time anyone re-runs the installer.
$existingPrintJobs = $null
if (Test-Path $localConfigPath) {
    try {
        $existing = Get-Content $localConfigPath -Raw | ConvertFrom-Json
        $signingKey   = $existing.Jwt.SigningKey
        $certPassword = $existing.Server.CertPassword
        if ($null -ne $existing.PrintJobs) { $existingPrintJobs = $existing.PrintJobs }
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

# ---- HTTPS cert ------------------------------------------------------------
# SANs via -DnsName (all become dNSName GeneralNames, including the LAN IPs).
# The {text}ip= SAN form is REJECTED by CertEnroll on Win10 22H2/Win11 --
# 0x80070057 "The parameter is incorrect" -- so plain ip= SANs cannot be
# produced with this cmdlet on current builds. Emitting IPs as dNSName
# entries matches the verified production masterpos-lan.pfx exactly.
# (Verified 2026-12-04 that -DnsName survives adding -Signer: a signed leaf
# still carries every SAN, LAN IPs still as dNSName entries.)
#
# TWO PATHS -- docs/PARITY-PLAN.md D5. SELF-SIGNED IS THE DEFAULT; the
# private CA is OPT-IN via -UsePrivateCa.
#
#   self-signed (DEFAULT -- every fresh install):
#       the cert's root of trust is itself, so a phone shows a warning once
#       ("Advanced -> Proceed"). NOTHING has to be installed on any device,
#       which is the property clients actually asked for: pushing a CA profile
#       onto every phone (and the extra iOS Certificate-Trust-Settings toggle)
#       was more friction than a single tap-through, and it was a per-device
#       chore on every device they ever buy.
#
#   private CA (opt-in -- -UsePrivateCa):
#       masterpos-root-ca      Cert:\LocalMachine\My  -- private key, signs
#                              Cert:\LocalMachine\Root -- so browsers ON this
#                              machine trust the leaf too
#       masterpos-root-ca.cer  public cert -- THIS is what a field tech hands
#                              to every phone/tablet that should see no warning
#       masterpos-lan.pfx      leaf signed by that CA (same name + path as
#                              before, so appsettings.Local.json is unchanged)
#       ca-record.txt          CA thumbprint (idempotency marker)
#       cert-issuer.txt        the leaf's issuer thumbprint -- tells a later
#                              SAN reissue that this pfx was CA-issued, so it
#                              can never silently downgrade to self-signed and
#                              break every device that trusts the CA
#
#       The CA is created ONCE and is never rotated by a reinstall: re-issuing
#       it would invalidate trust on every device that already installed it
#       (the same discipline as the JWT key reuse above). After a migration
#       EVERY device must be given masterpos-root-ca.cer.
#
#       Worth knowing before opting in: a private CA does NOT unlock the
#       Play Store app (step 2) -- store distribution wants a PUBLICLY trusted
#       cert, and Android apps targeting API 30+ ignore user-installed CAs
#       unless the app opts in. So opt in for a warning-free LAN, not as a
#       shortcut to the app stores.
#
#   Either way: an EXISTING install's cert is never swapped underneath it.
#   Phones may already trust today's exact cert, and changing the server cert
#   on an upgrade would strand every device with a certificate error
#   mid-service (the D3 "enroll first, then flip" lesson applied to TLS).
$dnsNames = @('localhost', $hostname) + @($lanIps) | Sort-Object -Unique
$sanText = $dnsNames -join ','

$caStore      = 'Cert:\LocalMachine\My'
$caRootStore  = 'Cert:\LocalMachine\Root'
$caSubject    = 'CN=MasterPOS Local Root CA'
$caCerPath    = Join-Path $AppDir "masterpos-root-ca.cer"
$caRecordPath = Join-Path $AppDir "ca-record.txt"
$issuerPath   = Join-Path $AppDir "cert-issuer.txt"

$caThumb  = if (Test-Path $caRecordPath) { (Get-Content $caRecordPath -Raw).Trim() } else { '' }
$issThumb = if (Test-Path $issuerPath)   { (Get-Content $issuerPath   -Raw).Trim() } else { '' }
$leafIsCaIssued = ($caThumb -ne '' -and $issThumb -eq $caThumb)

$needCert = -not (Test-Path $pfxPath)
if (-not $needCert -and (Test-Path $sanRecordPath)) {
    $needCert = ((Get-Content $sanRecordPath -Raw).Trim() -ne $sanText)
}
# Asking to migrate always reissues, even when the SAN set is unchanged --
# otherwise -UsePrivateCa would silently install a CA nobody uses.
if ($UsePrivateCa -and -not $leafIsCaIssued) {
    $needCert = $true
    Write-Log "-UsePrivateCa: migrating this install onto the private-CA certificate."
}
# Which path issues this round?
#   operator passed -UsePrivateCa -> CA (an explicit opt-in / migration)
#   already CA-issued              -> CA (a SAN reissue must not downgrade to
#                                     self-signed and break trusted devices)
#   everything else, INCLUDING a fresh install -> self-signed (the default:
#                                     no cert profile has to be installed on
#                                     any phone)
$useCa = $UsePrivateCa -or $leafIsCaIssued

$ca = $null
if ($useCa) {
    if ($caThumb -ne '') { $ca = Get-Item -LiteralPath "$caStore\$caThumb" -ErrorAction SilentlyContinue }
    if ($null -eq $ca) {
        if ($caThumb -ne '') {
            Write-Log "WARNING: the recorded root CA ($caThumb) is gone from the certificate store. A new one will be created, and EVERY device must then be given the new $caCerPath -- until they are, they show a certificate error."
        }
        Write-Log "Creating the private root CA (one-time -- never rotated by an upgrade)..."
        $ca = New-SelfSignedCertificate -Type Custom `
            -Subject $caSubject `
            -KeyUsage CertSign,CRLSign `
            -KeyExportPolicy Exportable `
            -CertStoreLocation $caStore `
            -NotAfter (Get-Date).AddYears(20) `
            -TextExtension @("2.5.29.19={critical}{text}CA=TRUE")
        Set-Content -LiteralPath $caRecordPath -Value $ca.Thumbprint -Encoding ascii
        Write-Log "Root CA created: $($ca.Thumbprint)"
    }

    # Trust the CA on THIS box (installer runs elevated, so LocalMachine\Root
    # is writable) -- without it the server's own browsers still warn.
    if (-not (Get-Item -LiteralPath "$caRootStore\$($ca.Thumbprint)" -ErrorAction SilentlyContinue)) {
        try {
            Export-Certificate -Cert $ca -FilePath $caCerPath -Force | Out-Null
            Import-Certificate -FilePath $caCerPath -CertStoreLocation $caRootStore | Out-Null
            Write-Log "Root CA trusted in LocalMachine\Root."
        } catch {
            Write-Log "WARNING: could not trust the root CA locally: $($_.Exception.Message) -- browsers ON this machine will warn."
        }
    }

    # The distributable public cert is rewritten every run: it is cheap, and
    # it must always exist for a field tech to hand to a new device.
    try { Export-Certificate -Cert $ca -FilePath $caCerPath -Force | Out-Null }
    catch { Write-Log "WARNING: could not export ${caCerPath}: $($_.Exception.Message)" }
}

if ($needCert) {
    if ($useCa) {
        Write-Log "Issuing HTTPS cert from the private CA (SAN dnsName entries: $sanText)..."
        $cert = New-SelfSignedCertificate `
            -Subject "CN=$hostname" `
            -DnsName $dnsNames `
            -Signer $ca `
            -CertStoreLocation $caStore `
            -KeyExportPolicy Exportable -KeySpec KeyExchange `
            -KeyUsage DigitalSignature,KeyEncipherment `
            -NotAfter (Get-Date).AddYears(10) `
            -TextExtension @("2.5.29.37={text}1.3.6.1.5.5.7.3.1")
        Set-Content -LiteralPath $issuerPath -Value $ca.Thumbprint -Encoding ascii

        # Prove the chain BEFORE exporting, so a leaf that would be rejected
        # on a customer's phone is caught here, in the install log.
        try {
            $chain = New-Object System.Security.Cryptography.X509Certificates.X509Chain
            $chain.ChainPolicy.RevocationMode = [System.Security.Cryptography.X509Certificates.X509RevocationMode]::NoCheck
            $chain.ChainPolicy.VerificationFlags = [System.Security.Cryptography.X509Certificates.X509VerificationFlags]::AllowUnknownCertificateAuthority
            $chain.ChainPolicy.ExtraStore.Add($ca) | Out-Null
            if (-not $chain.Build($cert)) {
                $why = ($chain.ChainStatus | ForEach-Object { $_.Status }) -join ', '
                Write-Log "WARNING: the issued cert does NOT chain to the root CA ($why) -- devices will reject it."
            } else {
                Write-Log "Cert chains to the root CA."
            }
        } catch { Write-Log "WARNING: chain verification failed: $($_.Exception.Message)" }
    } else {
        Write-Log "Issuing SELF-SIGNED HTTPS cert (the default path -- one tap-through per phone, nothing installed). Pass -UsePrivateCa for a warning-free LAN. SAN dnsName entries: $sanText"
        $cert = New-SelfSignedCertificate `
            -Subject "CN=$hostname" `
            -DnsName $dnsNames `
            -CertStoreLocation Cert:\LocalMachine\My `
            -KeyExportPolicy Exportable -KeySpec KeyExchange `
            -KeyUsage DigitalSignature,KeyEncipherment `
            -NotAfter (Get-Date).AddYears(10) `
            -TextExtension @("2.5.29.37={text}1.3.6.1.5.5.7.3.1")
        # A self-signed leaf must not claim a CA issued it.
        if (Test-Path $issuerPath) { Remove-Item -LiteralPath $issuerPath -Force }
    }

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
# PrintJobs is rebuilt from the EXISTING file first (so a re-run never
# silently resets PrintJobs:Mode -- the cutover in cutover-print.ps1, or a
# deliberate print-server CloudRelay), then filled with today's defaults for
# anything the site has never set. An explicitly passed -BuzzerHex still
# wins, because a caller naming it means to change it.
$printJobsCfg = [ordered]@{}
if ($null -ne $existingPrintJobs) {
    foreach ($p in $existingPrintJobs.PSObject.Properties) {
        if ($null -ne $p.Value) { $printJobsCfg[$p.Name] = $p.Value }
    }
}
if (-not $printJobsCfg.Contains('RetentionDays')) { $printJobsCfg['RetentionDays'] = 30 }
if ($PSBoundParameters.ContainsKey('BuzzerHex') -or -not $printJobsCfg.Contains('BuzzerCommandHex')) {
    $printJobsCfg['BuzzerCommandHex'] = $BuzzerHex
}
if ($printJobsCfg.Contains('Mode')) {
    Write-Log "Preserving existing PrintJobs:Mode = $($printJobsCfg['Mode'])."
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
    PrintJobs         = $printJobsCfg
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
# Use plain http:// for an on-prem target (the API's :5285): a device that
# has NOT installed masterpos-root-ca.cer will not validate an HTTPS LAN
# cert, and BOTH this script and the tray's HttpClient validate certificates
# (the tray is running on the server box, but a -UsePrivateCa install must
# keep working before every device has the .cer). Cloud targets carry a
# publicly-trusted certificate, so https works.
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