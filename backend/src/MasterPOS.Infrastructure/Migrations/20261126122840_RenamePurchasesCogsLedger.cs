using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace MasterPOS.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class RenamePurchasesCogsLedger : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            // ── 'Purchases / COGS' → 'Cost of Goods Sold' (data only) ───────
            //
            // Decision 11/26/2026 (perpetual inventory): purchases now debit
            // Stock in Hand, so this ledger is purely cost-of-sales — debited
            // when a sale closes — and the old name said the wrong thing.
            // Existing history must survive the rename (decision: "preserving
            // its existing history and references").
            //
            // Three cases per company:
            //  (a) free rename — nothing yet carries the new name, so the old
            //      row simply takes it: every journal line, opening balance,
            //      pin and link that pointed at it still points at it;
            //  (b) collision — a row by the new name already exists (someone
            //      created one by hand): every reference is MOVED onto it and
            //      the old row is retired, so the balance never splits in two;
            //  (c) the old row has child accounts — it cannot be retired
            //      safely, so it is left alone for a human to look at.
            //
            // Idempotent: re-running finds nothing to do.
            //
            // AutopostJournalWriter also resolves the pre-rename name on its
            // own (DefaultChartOfAccounts.LegacyAliases), so this migration is
            // belt, that code is braces — neither alone may split the ledger.

            migrationBuilder.Sql(@"
DECLARE @oldName nvarchar(200) = N'Purchases / COGS';
DECLARE @newName nvarchar(200) = N'Cost of Goods Sold';

-- (a) free rename
UPDATE o
SET o.Name = @newName
FROM Masters.ChartOfAccounts o
WHERE o.IsDeleted = 0
  AND o.IsSystemAccount = 0
  AND o.IsGroup = 0
  AND o.Name = @oldName
  AND NOT EXISTS (SELECT 1 FROM Masters.ChartOfAccounts n
                  WHERE n.CompanyId = o.CompanyId AND n.IsDeleted = 0 AND n.Name = @newName);

-- (b)/(c) pairs where BOTH names exist: collect the movable ones (no children)
DECLARE @pairs TABLE (Id uniqueidentifier NOT NULL, NewId uniqueidentifier NOT NULL);
INSERT INTO @pairs (Id, NewId)
SELECT o.Id, n.Id
FROM Masters.ChartOfAccounts o
JOIN Masters.ChartOfAccounts n
     ON n.CompanyId = o.CompanyId AND n.IsDeleted = 0 AND n.Name = @newName
WHERE o.IsDeleted = 0
  AND o.IsSystemAccount = 0
  AND o.IsGroup = 0
  AND o.Name = @oldName
  AND NOT EXISTS (SELECT 1 FROM Masters.ChartOfAccounts c
                  WHERE c.ParentAccountId = o.Id AND c.IsDeleted = 0);

UPDATE jl SET jl.AccountId = p.NewId
FROM Accounting.JournalEntryLines jl JOIN @pairs p ON p.Id = jl.AccountId;

UPDATE jl SET jl.SubLedgerAccountId = p.NewId
FROM Accounting.JournalEntryLines jl JOIN @pairs p ON p.Id = jl.SubLedgerAccountId;

UPDATE ob SET ob.AccountId = p.NewId
FROM Accounting.OpeningBalances ob JOIN @pairs p ON p.Id = ob.AccountId;

-- a payment mode pinned to the old ledger must follow it too
UPDATE pm SET pm.ChartOfAccountId = p.NewId
FROM Utility.PaymentModes pm JOIN @pairs p ON p.Id = pm.ChartOfAccountId;

UPDATE o SET o.IsDeleted = 1
FROM Masters.ChartOfAccounts o JOIN @pairs p ON p.Id = o.Id;
");
        }

        protected override void Down(MigrationBuilder migrationBuilder)
        {
            // Not reversed: renaming back would strand the ledger as
            // 'Purchases / COGS' again while the code posts to the new name,
            // which is precisely the split this migration exists to prevent.
        }
    }
}
