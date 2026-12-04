<#
.SYNOPSIS
  Compares a `dotnet test` TRX result against the known pre-existing failure
  baseline and fails the build on ANY deviation -- in either direction.

.DESCRIPTION
  Phase 0 of SAAS-ROADMAP: "baseline the 13 known WIP failures". This script
  IS that baseline, enforced mechanically instead of by memory.

  Two directions, both fatal:
    1. A failure NOT in the baseline  -> a regression (or a new WIP break).
       CI goes red; the change that introduced it is the thing to fix.
    2. A baseline failure that PASSED -> the entry is stale. Delete it from
       $KnownFailures below, otherwise the list silently rots into an excuse
       for failures it no longer describes.

  Exit codes: 0 = matches baseline exactly, 1 = deviation, 2 = could not read
  the TRX (missing/corrupt file -- also fatal, never a silent pass).

.NOTES
  The baseline is the AGENTS.md "Known pre-existing failures" set, verified
  against a live run on 2026-11-20 (13 failures / 138 passed / 151 total).
  Test names are fully-qualified (Namespace.Class.Method) as TRX records them.
#>
[CmdletBinding()]
param(
    [Parameter(Mandatory = $true)]
    [string]$TrxPath
)

# --- The baseline: pre-existing WIP failures, all inside WIP-modified test
# --- files (AGENTS.md). Remove an entry once its test is fixed; do NOT add
# --- new entries to make a red build green -- fix the test instead.
$KnownFailures = @(
    'MasterPOS.Tests.AccountingTests.Chart_of_accounts_seed_defaults_creates_protected_system_accounts'
    'MasterPOS.Tests.DiningTableAndDiscountOfferTests.Occupied_table_rejects_edit_and_delete_then_allows_both_again_once_vacant'
    'MasterPOS.Tests.InventoryTests.Carry_forward_previews_closing_balances_and_posts_a_reviewed_draft'
    'MasterPOS.Tests.RolesAndUsersTests.Deactivated_user_cannot_log_in_even_with_the_right_password_and_cannot_deactivate_themselves'
    'MasterPOS.Tests.RolesAndUsersTests.Reset_password_invalidates_the_old_password_and_accepts_the_new_one'
    'MasterPOS.Tests.RolesAndUsersTests.System_Admin_role_cannot_be_edited_or_deleted'
    'MasterPOS.Tests.SalesOrderTests.A_closed_order_rejects_further_line_changes'
    'MasterPOS.Tests.SalesOrderTests.Closing_an_order_deducts_Recipe_BOM_components_not_the_Recipe_itself_and_never_the_Service_line'
    'MasterPOS.Tests.SalesOrderTests.Manual_percent_discount_is_prorated_before_VAT_not_after'
    'MasterPOS.Tests.SalesOrderTests.Order_total_is_computed_correctly_across_a_VAT_line_a_Recipe_line_and_a_VAT_exempt_Service_line'
    'MasterPOS.Tests.UtilityTests.Audit_log_records_a_role_creation'
    'MasterPOS.Tests.UtilityTests.Payment_modes_lazy_seed_all_with_Cash_and_Card_on_by_default'
    'MasterPOS.Tests.WorkforceTests.Payroll_run_computes_PF_SSF_and_TDS_to_the_rupee_matching_hand_calculated_figures'
)

if (-not (Test-Path -LiteralPath $TrxPath)) {
    Write-Host "::error::TRX result not found at '$TrxPath' -- refusing to pass without evidence."
    exit 2
}

try {
    [xml]$trx = Get-Content -LiteralPath $TrxPath -Raw
}
catch {
    Write-Host "::error::Could not parse TRX at '$TrxPath': $($_.Exception.Message)"
    exit 2
}

# TRX keeps the outcome on UnitTestResult and the FQN on the UnitTest it
# points at (via testId) -- join them, because result names can be display
# names while definitions carry Class name + method name.
#
# The XPath uses local-name() throughout: a TRX document carries a DEFAULT
# namespace (http://microsoft.com/schemas/VisualStudio/TeamTest/2010), and a
# bare //UnitTestResult matches ZERO nodes against it -- which reads as
# "0 failed, 0 passed" and would silently mis-classify the whole run.
$defs = @{}
foreach ($u in $trx.SelectNodes("//*[local-name()='UnitTest']")) {
    $id = $u.GetAttribute('id')
    $method = $u.SelectSingleNode("*[local-name()='TestMethod']")
    if ($method) {
        $cls = $method.GetAttribute('className')
        $name = $method.GetAttribute('name')
        if ($cls -and $name) { $defs[$id] = "$cls.$name" }
    }
}

$failed = New-Object System.Collections.Generic.List[string]
$passed = New-Object System.Collections.Generic.List[string]
foreach ($r in $trx.SelectNodes("//*[local-name()='UnitTestResult']")) {
    $outcome = $r.GetAttribute('outcome')
    $fqn = $defs[$r.GetAttribute('testId')]
    if (-not $fqn) { $fqn = $r.GetAttribute('testName') }
    switch ($outcome) {
        'Failed' { $failed.Add($fqn) }
        'Passed' { $passed.Add($fqn) }
    }
}

Write-Host "TRX: $($failed.Count) failed, $($passed.Count) passed."
Write-Host "Baseline: $($KnownFailures.Count) known pre-existing failures."

# Direction 1 -- regressions: failed but not in the baseline.
$regressions = @($failed | Where-Object { $KnownFailures -notcontains $_ } | Sort-Object)

# Direction 2 -- stale baseline entries: known-failing but actually passed.
$stale = @($KnownFailures | Where-Object { $failed -notcontains $_ } | Sort-Object)

$bad = $false

if ($regressions.Count -gt 0) {
    $bad = $true
    Write-Host "::error::$($regressions.Count) failure(s) NOT in the known-WIP baseline -- these are regressions (or newly broken tests):"
    $regressions | ForEach-Object { Write-Host "  REGRESSION: $_" }
    Write-Host "  Fix the test/code, or -- only if this is a NEW pre-existing WIP break you have consciously accepted -- add it to `$KnownFailures in backend/tests/check-known-failures.ps1 AND to AGENTS.md."
}

if ($stale.Count -gt 0) {
    $bad = $true
    Write-Host "::error::$($stale.Count) baseline entr(y/ies) now PASS -- the baseline is stale and must be tightened:"
    $stale | ForEach-Object { Write-Host "  NOW PASSING: $_" }
    Write-Host "  Delete these from `$KnownFailures in backend/tests/check-known-failures.ps1 (and update AGENTS.md), so the list keeps naming real gaps."
}

if ($bad) { exit 1 }

Write-Host "Result matches the known-WIP baseline exactly ($($failed.Count) known failures, no regressions)."
exit 0
