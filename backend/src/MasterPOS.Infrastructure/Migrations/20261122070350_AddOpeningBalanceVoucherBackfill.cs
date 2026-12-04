using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace MasterPOS.Infrastructure.Migrations
{
    /// <inheritdoc />
    /// <summary>Runs AFTER AddOpeningBalanceVouchers has committed: every
    /// pre-existing single-row entry becomes its own one-line voucher
    /// ("OP-1", "OP-2", … per company). Without this they would all share
    /// the ALTER's default '' and the voucher list/get/delete would lump
    /// them into one bogus voucher. Kept in its own migration so the data
    /// UPDATE runs against already-committed DDL — the first version of
    /// this script targeted the CTE (`UPDATE n SET [VoucherNumber]`), a
    /// column the CTE doesn't have, so it failed with error 207 "Invalid
    /// column name" no matter what the DDL had done: the UPDATE target
    /// must be the real table, joined to the CTE for the row numbers.</summary>
    public partial class AddOpeningBalanceVoucherBackfill : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("""
                WITH numbered AS (
                    SELECT [Id], ROW_NUMBER() OVER (PARTITION BY [CompanyId] ORDER BY [AsOfDate], [CreatedAtUtc]) AS rn
                    FROM [Accounting].[OpeningBalances]
                    WHERE [VoucherNumber] = N''
                )
                UPDATE ob SET [VoucherNumber] = N'OP-' + CAST(n.rn AS nvarchar(10))
                FROM [Accounting].[OpeningBalances] ob
                JOIN numbered n ON n.Id = ob.Id;
                """);
        }

        /// <inheritdoc />
        /// <summary>Nothing to undo — the assigned numbers are data, and
        /// dropping them happens with the column in the first migration.</summary>
        protected override void Down(MigrationBuilder migrationBuilder)
        {
        }
    }
}
