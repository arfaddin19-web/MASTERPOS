# support-export.ps1 -- one-command support bundle for a MasterPOS install.
#
# Run where the software lives (the box that owns the API and the thermal
# printers). It produces a zip under .\Support\ with:
#   info.txt                 -- summary readout (processes, ports, HTTP/served
#                              hash vs on-disk build, SQL health, print queue)
#   appsettings-masked.json  -- config with secrets redacted
#   printers.txt             -- installed printer list
#   api-out.log / api-err.log / watchdog.log -- tail of each recent log
#   printjobs.sql.txt        -- raw PrintJobs snapshot (status counts + rows)
#   sql-health.txt           -- raw SQL output (db options, file sizes)
#
# Secrets are masked before anything lands in the zip (JWT signing key, cert
# password, any SQL password in the connection string). Nothing is uploaded
# anywhere and nothing is changed on the machine -- read-only.
#
# Keep this file pure ASCII (no em dashes / smart quotes) so PowerShell 5.1
# can always tokenize it regardless of codepage/BOM.

$ErrorActionPreference = 'Continue'
$ProgressPreference = 'SilentlyContinue'
$hostName = $env:COMPUTERNAME
$stamp = Get-Date -Format 'yyyyMMdd-HHmm'

$base = Split-Path -Parent $MyInvocation.MyCommand.Definition
$outDir = Join-Path $base 'Support'
$stage = Join-Path $outDir ("stage-" + $stamp)
New-Item -ItemType Directory -Force -Path $outDir | Out-Null
New-Item -ItemType Directory -Force -Path $stage | Out-Null

$infoLines = New-Object System.Collections.Generic.List[string]
function Add($s) { $infoLines.Add([string]$s) }
function Run($title, $body) {
    Add ""
    Add ("== " + $title + " ==")
    Add $body
}

Add ("MasterPOS support bundle - generated " + (Get-Date -Format 'yyyy-MM-dd HH:mm:ss'))
Add ("Machine            : " + $hostName)
Add ("OS                 : " + (Get-CimInstance Win32_OperatingSystem).Caption + " " + (Get-CimInstance Win32_OperatingSystem).Version)
$os = Get-CimInstance Win32_OperatingSystem
Add ("RAM free           : " + [math]::Round($os.FreePhysicalMemory / 1MB, 0) + " MB / total " + [math]::Round($os.TotalVisibleMemorySize / 1MB, 0) + " MB")
Add ("PowerShell         : " + $PSVersionTable.PSVersion)

# ---------- locate the install ----------
$installDir = $null
$exeProc = Get-Process -Name 'MasterPOS.Api' -ErrorAction SilentlyContinue
if ($exeProc) {
    $p = $exeProc | Select-Object -First 1
    $installDir = Split-Path -Parent $p.Path
}
if (-not $installDir) {
    foreach ($cand in @('C:\apibuild17', 'C:\MasterPOS\api', 'C:\Program Files\MasterPOS')) {
        if (Test-Path (Join-Path $cand 'MasterPOS.Api.exe')) { $installDir = $cand; break }
    }
}
Add ("Install dir        : " + $(if ($installDir) { $installDir } else { 'NOT FOUND' }))

$appSettings = $null
if ($installDir) { $cand = Join-Path $installDir 'appsettings.json'; if (Test-Path $cand) { $appSettings = $cand } }
if (-not $appSettings -and (Test-Path (Join-Path $base 'appsettings.json'))) { $appSettings = Join-Path $base 'appsettings.json' }

# ---------- api process + ports ----------
Run 'MasterPOS.Api processes' (@(Get-Process -Name 'MasterPOS.Api' -ErrorAction SilentlyContinue | ForEach-Object {
    "{0} started={1} path={2}" -f $_.Id, $_.StartTime, $_.Path }) -join "`n")
Add ("Total API processes : " + @(Get-Process -Name 'MasterPOS.Api' -ErrorAction SilentlyContinue).Count)

Run 'Ports 5285 / 443 / 5080 (owner pid)' (@(Get-NetTCPConnection -State Listen -ErrorAction SilentlyContinue |
    Where-Object { $_.LocalPort -in 5285,443,5080 } |
    ForEach-Object { "{0} {1} -> pid {2}" -f $_.LocalAddress, $_.LocalPort, $_.OwningProcess }) -join "`n")

# ---------- http + served-vs-disk hash checks ----------
$wwwRoot = $null
if ($installDir) { $c = Join-Path $installDir 'wwwroot'; if (Test-Path $c) { $wwwRoot = $c } }
$servedHash = '?'
$diskHashes = @()
try {
    $html = (Invoke-WebRequest -Uri 'http://127.0.0.1:5285/' -UseBasicParsing -TimeoutSec 15).Content
    if ($html -match 'assets/(index-[0-9A-Za-z_-]+)\.js') { $servedHash = $Matches[1] }
} catch { Add ("HTTP root check    : ERROR " + $_.Exception.Message) }
if ($wwwRoot) {
    $diskHashes = @(Get-ChildItem (Join-Path $wwwRoot 'assets') -Filter 'index-*.js' -Name -ErrorAction SilentlyContinue)
}
$verdict = if ($servedHash -match '^[0-9A-Za-z_-]+$' -and $diskHashes -contains ($servedHash + '.js')) { 'MATCH (serving the build on disk)' }
            elseif ($diskHashes.Count -eq 0) { 'no wwwroot assets found on disk' }
            else { 'MISMATCH -- the process on 5285 is serving a build that is NOT on disk. An orphan/stale API is holding the port.' }
Add ("Served JS hash     : " + $servedHash)
Add ("Disk wwwroot hashes: " + ($diskHashes -join ', '))
Add ("Hash verdict       : " + $verdict)
if ($wwwRoot) { Add ("wwwroot path       : " + $wwwRoot) }

Run 'Windows printers' (@(Get-CimInstance Win32_Printer -ErrorAction SilentlyContinue |
    ForEach-Object { "{0} | driver={1} | port={2} | status={3}" -f $_.Name, $_.DriverName, $_.PortName, $_.PrinterStatus }) -join "`n" )

Run 'Scheduled task MasterPOS API Watchdog' (@(Get-ScheduledTask -TaskName 'MasterPOS API Watchdog' -ErrorAction SilentlyContinue | ForEach-Object { $_.State }) -join ', ')

# ---------- config snapshot (masked) ----------
if ($appSettings) {
    try {
        $cfg = Get-Content -LiteralPath $appSettings -Raw -Encoding UTF8 | ConvertFrom-Json
        if ($cfg.Jwt) { $cfg.Jwt.SigningKey = '***masked***' }
        if ($cfg.Server) { $cfg.Server.CertPassword = '***masked***' }
        if ($cfg.License) { $cfg.License.PublicKey = '***masked***' }
        if ($cfg.ConnectionStrings -and $cfg.ConnectionStrings.Default) {
            $cfg.ConnectionStrings.Default = ($cfg.ConnectionStrings.Default -replace 'Password=[^;]+;', 'Password=***masked***;')
        }
        $cfg | ConvertTo-Json -Depth 12 | Out-File -FilePath (Join-Path $stage 'appsettings-masked.json') -Encoding UTF8
        Add ("Config             : " + $appSettings + " (masked copy in zip)")
    } catch {
        Add ("Config             : could not read/parse " + $appSettings + " -- " + $_.Exception.Message)
    }
} else {
    Add "Config             : appsettings.json not found"
}

# ---------- logs ----------
foreach ($logName in @('api-out.log', 'api-err.log', 'watchdog.log')) {
    $logPath = if ($installDir) { Join-Path $installDir $logName } else { Join-Path $base $logName }
    if (Test-Path $logPath) {
        Get-Content -LiteralPath $logPath -Tail 150 -ErrorAction SilentlyContinue |
            Out-File -FilePath (Join-Path $stage $logName) -Encoding UTF8
        Add ("Log " + $logName + "    : " + $logPath + " (last 150 lines in zip)")
    } else {
        Add ("Log " + $logName + "    : not present at " + $logPath)
    }
}

# ---------- SQL ----------
$sqlServer = 'localhost\SQLEXPRESS'
if ($appSettings) {
    try {
        $cfgMain = Get-Content -LiteralPath $appSettings -Raw -Encoding UTF8 | ConvertFrom-Json
        $cs = $cfgMain.ConnectionStrings.Default
        if (-not $cs) { $cs = $cfgMain.ConnectionStrings.MasterPOS }
        if ($cs -match 'Server=([^;]+)') { $sqlServer = $Matches[1] }
    } catch {
        Add ("WARN could not parse appsettings for connection string: " + $_.Exception.Message)
    }
}
$sqlcmd = $null
if (Get-Command sqlcmd -ErrorAction SilentlyContinue) { $sqlcmd = 'sqlcmd' }
else {
    foreach ($gd in @(
        'C:\Program Files\Microsoft SQL Server\Client SDK\ODBC\170\Tools\Binn\SQLCMD.EXE',
        'C:\Program Files\Microsoft SQL Server\150\Tools\Binn\SQLCMD.EXE',
        'C:\Program Files\Microsoft SQL Server\Client SDK\ODBC\130\Tools\Binn\SQLCMD.EXE',
        'C:\Windows\System32\SQLCMD.EXE')) {
        if (Test-Path $gd) { $sqlcmd = $gd; break }
    }
}

function Invoke-SqlCapture($query, $outFile) {
    if (-not $sqlcmd) { Add ("sqlcmd not found - SKIPPED: " + $query); return }
    $err = $null
    $out = & $sqlcmd -S $sqlServer -E -C -d MasterPOS -Q $query -y 0 -b 2>&1
    if ($LASTEXITCODE -ne 0) {
        Add ("SQL error (" + $sqlServer + "): " + ($out | Select-Object -First 3) -join '; ')
        Add "  query: $query"
        return
    }
    $out | Out-File -FilePath $outFile -Encoding UTF8 -Append
    Add ("SQL ok -> " + (Split-Path -Leaf $outFile))
}

Add ("SQL server         : " + $sqlServer)

Invoke-SqlCapture "SET NOCOUNT ON; SELECT name, state_desc, is_auto_close_on, is_auto_shrink_on, recovery_model_desc FROM sys.databases WHERE name='MasterPOS';" (Join-Path $stage 'sql-health.txt')
Invoke-SqlCapture "SET NOCOUNT ON; SELECT mf.name, mf.type_desc, CAST(mf.size*8.0/1024 AS INT) AS size_mb, mf.physical_name FROM sys.master_files mf WHERE mf.database_id = DB_ID('MasterPOS');" (Join-Path $stage 'sql-health.txt')
Invoke-SqlCapture "SET NOCOUNT ON; SELECT Status, COUNT(*) AS Cnt FROM PrintJobs GROUP BY Status; SELECT TOP 20 Id, DocName, Printer, Status, Copies, Cut, CreatedAtUtc, CompletedAtUtc, LEFT(ISNULL(LastError,''),200) AS LastError FROM PrintJobs ORDER BY Id DESC;" (Join-Path $stage 'printjobs.sql.txt')

# ---------- zip it ----------
$zip = Join-Path $outDir ("MasterPOS-Support-" + $hostName + "-" + $stamp + ".zip")
$infoLines | Out-File -FilePath (Join-Path $stage 'info.txt') -Encoding UTF8
Compress-Archive -Path (Join-Path $stage '*') -DestinationPath $zip -CompressionLevel Optimal -Force
Remove-Item -LiteralPath $stage -Recurse -Force -ErrorAction SilentlyContinue

Write-Output ('')
Write-Output ('Bundle written: ' + $zip)
Write-Output ('')
Write-Output '--- quick summary ---'
Write-Output ("API processes: " + @(Get-Process -Name 'MasterPOS.Api' -ErrorAction SilentlyContinue).Count)
Write-Output ("Served hash   : " + $servedHash + "  [" + $verdict + "]")
Write-Output ("SQL server    : " + $sqlServer)
Write-Output ('')
Write-Output 'Send this zip + a one-line description of the problem to the support.'; Write-Output ('')