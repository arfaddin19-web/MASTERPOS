using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace MasterPOS.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class RetirePeriodicStockAccounts : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            // ── Retire the periodic-inventory ledgers (data only) ─────────
            //
            // Decision 11/26/2026: stock is accounted on the perpetual model —
            // purchases Dr "Stock in Hand", sales Cr "Stock in Hand" at cost —
            // so the old periodic pair 'Opening Stock' (Direct Expenses) and
            // 'Closing Stock' (Direct Income) has no further use: no code
            // posts to either (verified: they were never touched by a journal),
            // and a new install no longer seeds them.
            //
            // Existing installs: retire a row ONLY when it is provably unused —
            // no journal lines, no opening balance pointing at it, no child
            // accounts. Anything with history is deliberately KEPT so the books
            // still explain themselves ("retain historical"). 'Purchase Return'
            // and 'Sales Return' are untouched — they stay active by decision.
            //
            // Soft delete only: a hard delete would break a future FK pin
            // (payment modes can be pinned to a ledger) and loses nothing
            // anyway, since the row only disappears from the live chart.

            migrationBuilder.Sql(@"
DECLARE @retired TABLE (Name nvarchar(200) NOT NULL);
INSERT INTO @retired (Name) VALUES (N'Opening Stock'), (N'Closing Stock');

UPDATE d
SET d.IsDeleted = 1
FROM Masters.ChartOfAccounts d
JOIN @retired r ON r.Name = d.Name
WHERE d.IsDeleted = 0
  AND d.IsSystemAccount = 0
  AND d.IsGroup = 0
  AND NOT EXISTS (SELECT 1 FROM Accounting.JournalEntryLines l WHERE l.AccountId = d.Id)
  AND NOT EXISTS (SELECT 1 FROM Accounting.OpeningBalances o WHERE o.AccountId = d.Id)
  AND NOT EXISTS (SELECT 1 FROM Masters.ChartOfAccounts c WHERE c.ParentAccountId = d.Id AND c.IsDeleted = 0);
");
        }

        protected override void Down(MigrationBuilder migrationBuilder)
        {
            // Deliberately not reversed: resurrecting a ledger the perpetual
            // model replaced would recreate the exact confusion this retires.
            // A vendor can re-add the row by hand if a report ever needs it.
        }
    }
}
