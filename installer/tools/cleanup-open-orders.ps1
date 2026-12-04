<#
.SYNOPSIS
  Cancels stale open POS drafts directly in SQL -- the manual twin of the API's
  Orders:StaleOpenDays background sweep (StaleOpenOrderCleanupService), for client
  installs that need the cleanup right now or where the sweep is switched off.

.DESCRIPTION
  Mirrors OrderService.CancelAsync / CancelStaleDraftsAsync exactly, so the tool
  can never do what a hand cancel at the POS would refuse:
    * candidates: Orders still Open/OnHold, opened more than -Days ago, not soft-deleted
    * NEVER touches PartiallyPaid (money was recorded against it) -- shown as SKIP
    * skips any order with payments recorded or kitchen-released/served items
    * sets Status/CancelReason/ClosedAtUtc and frees the dining table ONLY when no
      other live order still sits on it
    * writes the same field-level Utility.AuditTrail rows the API path writes
      (UserId NULL = action taken outside a user request)

  Default is a DRY RUN: it only prints what it would do. Re-run with -Apply.

  Reads the connection string from the install's appsettings.Local.json (falls
  back to appsettings.json); use -ConfigPath for a non-default install folder.

.PARAMETER Days
  Age threshold in days, default 7. Orders opened more than Days ago qualify.

.PARAMETER Reason
  CancelReason written on each order. Default: Stale draft - auto-cleaned by tool.

.PARAMETER ConfigPath
  Full path to the appsettings JSON holding ConnectionStrings:Default.

.PARAMETER Apply
  Actually perform the cancellation. Without this switch nothing is changed.

.EXAMPLE
  .\cleanup-open-orders.ps1
  Previews which drafts would be cancelled and which are skipped and why.

.EXAMPLE
  .\cleanup-open-orders.ps1 -Days 3 -Apply
  Cancels every draft older than 3 days that has no money and no served items.
#>
[CmdletBinding()]
param(
    [int]$Days = 7,
    [string]$Reason = "",
    [string]$ConfigPath = "",
    [switch]$Apply
)

$ErrorActionPreference = 'Stop'

if ($Days -lt 1) {
    Write-Host "ERROR: -Days must be at least 1 (0 or negative would mean cancel everything)." -ForegroundColor Red
    exit 1
}
if (-not $Reason) {
    $Reason = "Stale draft - auto-cleaned by tool (>$Days days)"
}

# --- locate the install's configuration -------------------------------------
$candidates = @()
if ($ConfigPath) {
    $candidates += $ConfigPath
}
else {
    # provision.ps1 writes appsettings.Local.json into the install folder and
    # Local outranks appsettings.json at boot, so Local wins when both exist.
    $candidates += "C:\MasterPOS\appsettings.Local.json"
    $candidates += "C:\MasterPOS\appsettings.json"
}
$configFile = $candidates | Where-Object { Test-Path -LiteralPath $_ } | Select-Object -First 1
if (-not $configFile) {
    Write-Host "ERROR: no appsettings found. Tried:" -ForegroundColor Red
    $candidates | ForEach-Object { Write-Host "  $_" -ForegroundColor Red }
    Write-Host "Pass -ConfigPath <full path to appsettings.Local.json>." -ForegroundColor Red
    exit 1
}

try {
    $cfg = Get-Content -LiteralPath $configFile -Raw | ConvertFrom-Json
    $connStr = $cfg.ConnectionStrings.Default
}
catch {
    Write-Host "ERROR: could not parse ${configFile}: $($_.Exception.Message)" -ForegroundColor Red
    exit 1
}
if (-not $connStr) {
    Write-Host "ERROR: $configFile has no ConnectionStrings:Default." -ForegroundColor Red
    exit 1
}

$csb = New-Object System.Data.SqlClient.SqlConnectionStringBuilder($connStr)
Write-Host "Config : $configFile"
Write-Host "Target : $($csb.DataSource) / $($csb.InitialCatalog)"
Write-Host "Rule   : Open/OnHold drafts older than $Days day(s), no payments, no kitchen-released items"
Write-Host "Mode   : $(if ($Apply) { 'APPLY - orders will be cancelled' })$(if (-not $Apply) { 'DRY RUN - nothing will be changed (re-run with -Apply)' })"
Write-Host ""

# --- shared guard predicate (mirrors CancelAsync / CancelStaleDraftsAsync) ---
# Payments: CancelAsync counts every payment row the EF include loads (no
# IsDeleted filter), so none here either. Lines: the EF include filters
# !IsDeleted, and only Ready/Served (kitchen released = food left the pass)
# block a cancel -- Sent/Preparing do not.
$guardSelect = @"
SELECT
    o.OrderNumber,
    o.Status,
    o.GrandTotalAmount AS Total,
    DATEDIFF(day, o.OpenedAtUtc, SYSUTCDATETIME()) AS AgeDays,
    CASE
        WHEN o.Status = N'PartiallyPaid' THEN N'SKIP - payments recorded (reconcile by hand)'
        WHEN EXISTS (SELECT 1 FROM Sales.OrderPayments p WHERE p.OrderId = o.Id)
            THEN N'SKIP - payments recorded (reconcile by hand)'
        WHEN EXISTS (SELECT 1 FROM Sales.OrderLines l
                     WHERE l.OrderId = o.Id AND l.IsDeleted = 0
                       AND l.KotStatus IN (N'Ready', N'Served'))
            THEN N'SKIP - kitchen released/served (settle at the POS first)'
        ELSE N'CANCEL'
    END AS Action
FROM Sales.Orders o
WHERE o.IsDeleted = 0
  AND o.Status IN (N'Open', N'OnHold', N'PartiallyPaid')
  AND o.OpenedAtUtc < DATEADD(day, -@Days, SYSUTCDATETIME())
ORDER BY CASE WHEN o.Status = N'PartiallyPaid' THEN 1
              WHEN EXISTS (SELECT 1 FROM Sales.OrderPayments p WHERE p.OrderId = o.Id) THEN 1
              WHEN EXISTS (SELECT 1 FROM Sales.OrderLines l
                           WHERE l.OrderId = o.Id AND l.IsDeleted = 0
                             AND l.KotStatus IN (N'Ready', N'Served')) THEN 1
              ELSE 0 END,
         o.OpenedAtUtc
"@

$conn = New-Object System.Data.SqlClient.SqlConnection($connStr)
try {
    $conn.Open()
}
catch {
    Write-Host "ERROR: cannot connect to $($csb.DataSource)/$($csb.InitialCatalog): $($_.Exception.Message)" -ForegroundColor Red
    exit 1
}

try {
    # --- preview (always shown: the decision list, apply or not) -------------
    $preview = $conn.CreateCommand()
    $preview.CommandText = $guardSelect
    [void]$preview.Parameters.AddWithValue('@Days', $Days)
    $adapter = New-Object System.Data.SqlClient.SqlDataAdapter($preview)
    $table = New-Object System.Data.DataTable
    [void]$adapter.Fill($table)

    if ($table.Rows.Count -eq 0) {
        Write-Host "Nothing stale: no drafts older than $Days day(s)." -ForegroundColor Green
        exit 0
    }

    Write-Host "Stale drafts found ($($table.Rows.Count)):" -ForegroundColor Cyan
    $table | Format-Table -AutoSize

    $cancelCount = @($table | Where-Object { $_.Action -eq 'CANCEL' }).Count
    $skipCount = $table.Rows.Count - $cancelCount
    if ($cancelCount -eq 0) {
        Write-Host "Nothing cancellable: all $skipCount row(s) carry money or served items and need a human." -ForegroundColor Yellow
        exit 0
    }
    if (-not $Apply) {
        Write-Host "$cancelCount order(s) WOULD be cancelled, $skipCount skipped. Re-run with -Apply to execute." -ForegroundColor Yellow
        exit 0
    }

    # --- apply: one transaction, guards re-checked inside the UPDATE ---------
    # The WHERE repeats every guard, so an order that changes state between the
    # preview and this statement is simply not matched (no TOCTOU hole).
    # Sales.trg_Orders_BlockChangesOnClosed only rejects changes to rows that
    # were ALREADY Paid/Cancelled in DELETED -- our rows are Open/OnHold, so the
    # transition passes, exactly like the API path.
    $sql = @"
SET QUOTED_IDENTIFIER ON;
SET ANSI_NULLS ON;
DECLARE @now datetime2 = SYSUTCDATETIME();
DECLARE @done TABLE (
    Id uniqueidentifier PRIMARY KEY,
    CompanyId uniqueidentifier,
    OrderNumber nvarchar(100),
    TableId uniqueidentifier NULL,
    OldStatus nvarchar(40),
    OldReason nvarchar(max),
    OldClosedAt datetime2 NULL
);

UPDATE o
SET o.Status = N'Cancelled',
    o.CancelReason = @Reason,
    o.ClosedAtUtc = @now,
    o.ModifiedAtUtc = @now,
    o.ModifiedByUserId = NULL
OUTPUT inserted.Id, inserted.CompanyId, inserted.OrderNumber, inserted.TableId,
       deleted.Status, deleted.CancelReason, deleted.ClosedAtUtc INTO @done
FROM Sales.Orders o
WHERE o.IsDeleted = 0
  AND o.Status IN (N'Open', N'OnHold')
  AND o.OpenedAtUtc < DATEADD(day, -@Days, @now)
  AND NOT EXISTS (SELECT 1 FROM Sales.OrderPayments p WHERE p.OrderId = o.Id)
  AND NOT EXISTS (SELECT 1 FROM Sales.OrderLines l
                  WHERE l.OrderId = o.Id AND l.IsDeleted = 0
                    AND l.KotStatus IN (N'Ready', N'Served'));

-- Field-level audit trail, same shape AuditTrailInterceptor writes for the API
-- path: UserId NULL (no user in scope), old/new values per changed property,
-- Summary "Changed N field(s)". Only properties that actually changed are
-- emitted, matching the interceptor's diff.
INSERT INTO Utility.AuditTrail (CompanyId, UserId, EntityName, EntityId, Action, Summary, PropertyChanges, OccurredAtUtc)
SELECT
    d.CompanyId,
    NULL,
    N'Sales.Order',
    d.Id,
    N'Updated',
    N'Changed ' + CAST(
          (CASE WHEN d.OldReason IS NULL OR d.OldReason <> @Reason THEN 1 ELSE 0 END)
        + (CASE WHEN d.OldClosedAt IS NULL OR d.OldClosedAt <> @now THEN 1 ELSE 0 END)
        + (CASE WHEN d.OldStatus = N'Cancelled' THEN 0 ELSE 1 END) AS nvarchar(10)) + N' field(s)',
    N'[' + LEFT(
          (CASE WHEN d.OldReason IS NULL OR d.OldReason <> @Reason
                THEN CONCAT(N'{"Property":"CancelReason","OldValue":',
                            CASE WHEN d.OldReason IS NULL THEN N'null'
                                 ELSE CONCAT(N'"', REPLACE(REPLACE(d.OldReason, N'\', N'\\'), N'"', N'\"'), N'"') END,
                            N',"NewValue":"',
                            REPLACE(REPLACE(@Reason, N'\', N'\\'), N'"', N'\"'),
                            N'"},')
                ELSE N'' END)
        + (CASE WHEN d.OldClosedAt IS NULL OR d.OldClosedAt <> @now
                THEN CONCAT(N'{"Property":"ClosedAtUtc","OldValue":',
                            CASE WHEN d.OldClosedAt IS NULL THEN N'null'
                                 ELSE CONCAT(N'"', CONVERT(nvarchar(33), d.OldClosedAt, 126), N'Z"') END,
                            N',"NewValue":"', CONVERT(nvarchar(33), @now, 126), N'Z"},')
                ELSE N'' END)
        + (CASE WHEN d.OldStatus = N'Cancelled' THEN N''
                ELSE CONCAT(N'{"Property":"Status","OldValue":',
                            CASE d.OldStatus WHEN N'Open' THEN N'0' WHEN N'OnHold' THEN N'4' ELSE N'0' END,
                            N',"NewValue":3},')
                END),
        LEN((CASE WHEN d.OldReason IS NULL OR d.OldReason <> @Reason
                  THEN CONCAT(N'{"Property":"CancelReason","OldValue":',
                              CASE WHEN d.OldReason IS NULL THEN N'null'
                                   ELSE CONCAT(N'"', REPLACE(REPLACE(d.OldReason, N'\', N'\\'), N'"', N'\"'), N'"') END,
                              N',"NewValue":"',
                              REPLACE(REPLACE(@Reason, N'\', N'\\'), N'"', N'\"'),
                              N'"},')
                  ELSE N'' END)
          + (CASE WHEN d.OldClosedAt IS NULL OR d.OldClosedAt <> @now
                  THEN CONCAT(N'{"Property":"ClosedAtUtc","OldValue":',
                              CASE WHEN d.OldClosedAt IS NULL THEN N'null'
                                   ELSE CONCAT(N'"', CONVERT(nvarchar(33), d.OldClosedAt, 126), N'Z"') END,
                              N',"NewValue":"', CONVERT(nvarchar(33), @now, 126), N'Z"},')
                  ELSE N'' END)
          + (CASE WHEN d.OldStatus = N'Cancelled' THEN N''
                  ELSE CONCAT(N'{"Property":"Status","OldValue":',
                              CASE d.OldStatus WHEN N'Open' THEN N'0' WHEN N'OnHold' THEN N'4' ELSE N'0' END,
                              N',"NewValue":3},')
                  END) + N'|') - 2) + N']',
    @now
FROM @done d;

-- Free the tables the cancelled drafts were sitting on -- but only where no
-- OTHER live order (Open/OnHold/PartiallyPaid, not deleted) still references
-- them: a stale draft's table may have been re-seated via transfer/split.
DECLARE @vacated TABLE (
    Id uniqueidentifier PRIMARY KEY,
    CompanyId uniqueidentifier,
    TableNumber nvarchar(100),
    OldStatus nvarchar(40)
);
UPDATE t
SET t.Status = N'Vacant',
    t.ModifiedAtUtc = @now,
    t.ModifiedByUserId = NULL
OUTPUT inserted.Id, inserted.CompanyId, inserted.TableNumber, deleted.Status INTO @vacated
FROM Masters.DiningTables t
WHERE t.Id IN (SELECT TableId FROM @done WHERE TableId IS NOT NULL)
  AND t.Status <> N'Vacant'
  AND NOT EXISTS (SELECT 1 FROM Sales.Orders o
                  WHERE o.TableId = t.Id AND o.IsDeleted = 0
                    AND o.Status IN (N'Open', N'OnHold', N'PartiallyPaid'));

INSERT INTO Utility.AuditTrail (CompanyId, UserId, EntityName, EntityId, Action, Summary, PropertyChanges, OccurredAtUtc)
SELECT v.CompanyId, NULL, N'Masters.DiningTable', v.Id, N'Updated', N'Changed 1 field(s)',
       N'[{"Property":"Status","OldValue":' +
           CASE v.OldStatus WHEN N'Occupied' THEN N'1' WHEN N'PartiallyPaid' THEN N'2' ELSE N'0' END +
           N',"NewValue":0}]',
       @now
FROM @vacated v;

SELECT OrderNumber FROM @done ORDER BY OrderNumber;
SELECT TableNumber FROM @vacated ORDER BY TableNumber;
"@

    $tx = $conn.BeginTransaction()
    try {
        $cmd = $conn.CreateCommand()
        $cmd.Transaction = $tx
        $cmd.CommandText = $sql
        [void]$cmd.Parameters.AddWithValue('@Days', $Days)
        [void]$cmd.Parameters.AddWithValue('@Reason', $Reason)

        $reader = $cmd.ExecuteReader()

        # result set 1: cancelled order numbers
        $cancelled = @()
        while ($reader.Read()) { $cancelled += [string]$reader.GetValue(0) }
        # result set 2: vacated table numbers
        [void]$reader.NextResult()
        $vacatedTables = @()
        while ($reader.Read()) { $vacatedTables += [string]$reader.GetValue(0) }
        $reader.Close()

        $tx.Commit()

        Write-Host "Cancelled $($cancelled.Count) order(s):" -ForegroundColor Green
        $cancelled | ForEach-Object { Write-Host "  $_" -ForegroundColor Green }
        if ($vacatedTables.Count -gt 0) {
            Write-Host "Vacated table(s): $($vacatedTables -join ', ')" -ForegroundColor Green
        }
        if ($skipCount -gt 0) {
            Write-Host "$skipCount row(s) were NOT cancellable (see Action column above) -- settle them at the POS, then re-run." -ForegroundColor Yellow
        }
        Write-Host "Audit trail rows written to Utility.AuditTrail (UserId NULL = tool run)." -ForegroundColor Green
        exit 0
    }
    catch {
        # Rollback can itself throw if the server already aborted the
        # transaction (e.g. a trigger ROLLBACK) -- never mask the real error.
        try { $tx.Rollback() } catch { }
        Write-Host "ERROR: cancelled nothing (whole transaction rolled back): $($_.Exception.Message)" -ForegroundColor Red
        exit 1
    }
}
finally {
    $conn.Close()
}
