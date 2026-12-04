using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace MasterPOS.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class AddOpeningBalanceVouchers : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            // Conditional raw SQL for all three objects below — same reason as
            // the VoucherNumber ALTER further down: a database that got these
            // from another line of work (a client upgraded by a different
            // build, a restored backup) already has some of them, and a plain
            // DropIndex/AddColumn/CreateIndex then fails MID-CHAIN. The
            // migrator stops with a partially-applied history, which nothing
            // can repair short of dropping the database — so every statement
            // here is a no-op when its object is already in the right state.
            migrationBuilder.Sql("""
                IF EXISTS (SELECT 1 FROM sys.indexes WHERE object_id = OBJECT_ID(N'Accounting.OpeningBalances') AND name = N'IX_OpeningBalances_CompanyId')
                    DROP INDEX [IX_OpeningBalances_CompanyId] ON [Accounting].[OpeningBalances];
                """);

            migrationBuilder.Sql("""
                IF COL_LENGTH(N'Accounting.OpeningBalances', N'Narration') IS NULL
                    ALTER TABLE [Accounting].[OpeningBalances] ADD [Narration] nvarchar(500) NULL;
                """);

            // Conditional raw SQL instead of AddColumn: the live MasterPOS DB
            // already had this column from a partially-applied attempt, and a
            // plain ALTER then fails the whole migration with 2705 "column
            // specified more than once". COL_LENGTH only takes a string, so
            // nothing in this migration depends on the column existing yet.
            migrationBuilder.Sql("""
                IF COL_LENGTH(N'Accounting.OpeningBalances', N'VoucherNumber') IS NULL
                    ALTER TABLE [Accounting].[OpeningBalances] ADD [VoucherNumber] nvarchar(20) NOT NULL DEFAULT N'';
                """);

            // The legacy-row backfill lives in the FOLLOWING migration
            // (AddOpeningBalanceVoucherBackfill) — DDL here, data UPDATE
            // there, each in its own transaction. (The backfill's first
            // version was simply an invalid statement — `UPDATE n SET
            // [VoucherNumber]` targeted the CTE, not the table — and died
            // with error 207 "Invalid column name" regardless of what the
            // DDL did; see that migration for the corrected form.)

            migrationBuilder.Sql("""
                IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE object_id = OBJECT_ID(N'Accounting.OpeningBalances') AND name = N'IX_OpeningBalances_CompanyId_VoucherNumber')
                    CREATE INDEX [IX_OpeningBalances_CompanyId_VoucherNumber] ON [Accounting].[OpeningBalances] ([CompanyId], [VoucherNumber]);
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_OpeningBalances_CompanyId_VoucherNumber",
                schema: "Accounting",
                table: "OpeningBalances");

            migrationBuilder.DropColumn(
                name: "Narration",
                schema: "Accounting",
                table: "OpeningBalances");

            migrationBuilder.DropColumn(
                name: "VoucherNumber",
                schema: "Accounting",
                table: "OpeningBalances");

            migrationBuilder.CreateIndex(
                name: "IX_OpeningBalances_CompanyId",
                schema: "Accounting",
                table: "OpeningBalances",
                column: "CompanyId");
        }
    }
}
