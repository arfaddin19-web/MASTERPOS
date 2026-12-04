using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace MasterPOS.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class HealChartOfAccountsParents : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            // ── Heal an existing chart of accounts (data only, no DDL) ────
            //
            // Two real defects fixed here, both proven on the live MasterPOS DB:
            //
            //  (1) DUPLICATE LEDGERS. The seed used to create 'Purchase A/c',
            //      'Sales A/c', 'VAT Payables', 'VAT Receivables' and 'Salary',
            //      but the auto-posting code writes to 'Purchases / COGS',
            //      'Sales Revenue', 'VAT Payable', 'Input VAT' and
            //      'Salaries & Wages'. Every seeded one of the five was empty
            //      (0 journal lines) while its twin carried all the history —
            //      exactly the "which purchase account works?" confusion.
            //      A dead twin is RENAMED onto the live name when that name is
            //      still free (nothing to collide with), so history follows the
            //      working ledger; whatever is left over is soft-deleted ONLY
            //      when provably unused — the same guard the 'Reset Defaults'
            //      endpoint applies (no journal lines, no opening balances,
            //      no child accounts).
            //
            //  (2) ORPHAN ROOT LEDGERS. AutopostJournalWriter created missing
            //      accounts with ParentAccountId = NULL, so Purchases / COGS,
            //      Sales Revenue, the tax ledgers, cheques, advances… all sat
            //      outside every group. Step 3 drops them into their group.
            //
            // Nothing here touches a journal line, an amount or a CompanyId:
            // AccountType and the lines alone drive the Trial Balance / P&L /
            // Balance Sheet, so reported numbers are unchanged.

            migrationBuilder.Sql(@"
DECLARE @pairs TABLE (DeadName nvarchar(200) NOT NULL, LiveName nvarchar(200) NOT NULL);
INSERT INTO @pairs (DeadName, LiveName) VALUES
    (N'Purchase A/c',  N'Purchases / COGS'),
    (N'Sales A/c',     N'Sales Revenue'),
    (N'VAT Payables',  N'VAT Payable'),
    (N'VAT Receivables', N'Input VAT'),
    (N'Salary',        N'Salaries & Wages');

-- 1. Rename the dead duplicate onto the working name when the company has
--    no live row by that name yet (rename beats delete: any history,
--    opening balance or pin attached to it keeps pointing somewhere valid).
UPDATE d
SET d.Name = p.LiveName
FROM Masters.ChartOfAccounts d
JOIN @pairs p ON p.DeadName = d.Name
WHERE d.IsDeleted = 0
  AND d.IsSystemAccount = 0
  AND d.IsGroup = 0
  AND NOT EXISTS (SELECT 1 FROM Masters.ChartOfAccounts t
                  WHERE t.CompanyId = d.CompanyId AND t.IsDeleted = 0 AND t.Name = p.LiveName);

-- 2. Anything still carrying a dead name is a true duplicate: soft-delete it
--    only when provably unused (otherwise leave it untouched for manual
--    review — silently dropping an account with lines would be a lie).
UPDATE d
SET d.IsDeleted = 1
FROM Masters.ChartOfAccounts d
JOIN @pairs p ON p.DeadName = d.Name
WHERE d.IsDeleted = 0
  AND d.IsSystemAccount = 0
  AND d.IsGroup = 0
  AND NOT EXISTS (SELECT 1 FROM Accounting.JournalEntryLines l WHERE l.AccountId = d.Id)
  AND NOT EXISTS (SELECT 1 FROM Accounting.OpeningBalances o WHERE o.AccountId = d.Id)
  AND NOT EXISTS (SELECT 1 FROM Masters.ChartOfAccounts c WHERE c.ParentAccountId = d.Id AND c.IsDeleted = 0);

-- 3. Reparent parentless auto-created ledgers into their group. Group rows
--    are seeded first and are system accounts, so they exist on any
--    installed company; an unknown name matches no group and stays where it
--    is (the JOIN is the guard, nothing is forced).
DECLARE @map TABLE (Name nvarchar(200) NOT NULL, ParentName nvarchar(200) NOT NULL);
INSERT INTO @map (Name, ParentName) VALUES
    (N'Purchases / COGS',        N'Direct Expenses'),
    (N'Purchase Return',         N'Direct Expenses'),
    (N'Discount on Purchase',   N'Direct Expenses'),
    (N'Rounding',                N'Direct Expenses'),
    (N'Opening Stock',           N'Direct Expenses'),
    (N'Freight & Cartage',       N'Direct Expenses'),
    (N'Sales Revenue',           N'Direct Income'),
    (N'Sales Return',            N'Direct Income'),
    (N'Discount on Sales',       N'Direct Income'),
    (N'Closing Stock',           N'Direct Income'),
    (N'Cash',                    N'Current Assets'),
    (N'Bank',                    N'Current Assets'),
    (N'Sundry Debtors',          N'Current Assets'),
    (N'Input VAT',               N'Current Assets'),
    (N'Stock in Hand',           N'Current Assets'),
    (N'Outstanding Cheques',     N'Current Assets'),
    (N'Cheques in Hand',         N'Current Assets'),
    (N'Employee Advances',       N'Current Assets'),
    (N'Staff Credit Receivable', N'Current Assets'),
    (N'Sundry Creditors',        N'Current Liabilities'),
    (N'VAT Payable',             N'Current Liabilities'),
    (N'TDS Payable',             N'Current Liabilities'),
    (N'Salaries Payable',        N'Current Liabilities'),
    (N'Cheques Issued',          N'Current Liabilities'),
    (N'PF Payable',              N'Current Liabilities'),
    (N'SSF Payable',             N'Current Liabilities'),
    (N'Term Loans',              N'Long-term Liabilities'),
    (N'Salaries & Wages',        N'Indirect Expenses'),
    (N'Cash Out',                N'Indirect Expenses'),
    (N'Rent',                    N'Indirect Expenses'),
    (N'Utilities',               N'Indirect Expenses'),
    (N'Office Expenses',         N'Indirect Expenses'),
    (N'Depreciation',            N'Indirect Expenses'),
    (N'Miscellaneous Expenses',  N'Indirect Expenses'),
    (N'Interest Income',         N'Indirect Income'),
    (N'Other Income',            N'Indirect Income'),
    (N'Discount Received',       N'Indirect Income');

UPDATE a
SET a.ParentAccountId = g.Id
FROM Masters.ChartOfAccounts a
JOIN @map m ON m.Name = a.Name
JOIN Masters.ChartOfAccounts g
     ON g.CompanyId = a.CompanyId
    AND g.IsDeleted = 0
    AND g.IsGroup = 1
    AND g.Name = m.ParentName
WHERE a.IsDeleted = 0
  AND a.IsGroup = 0
  AND a.ParentAccountId IS NULL;
");
        }

        protected override void Down(MigrationBuilder migrationBuilder)
        {
            // Data-only repair: renames / soft-deletes / re-parents are
            // deliberately NOT reversed — there is no meaningful "before" to
            // return to, and restoring the duplicates would recreate the
            // original bug.
        }
    }
}
