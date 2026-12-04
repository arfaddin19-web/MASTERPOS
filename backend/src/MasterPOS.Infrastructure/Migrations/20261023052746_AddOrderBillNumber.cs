using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace MasterPOS.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class AddOrderBillNumber : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            // Older builds overwrote OrderNumber with the leased bill serial at
            // close, leaving BillNo empty. Copy that serial into BillNo so paid
            // history keeps its invoice identity (VAT register, reprints,
            // returns) while new bills keep OrderNumber = ORD-… untouched.
            // Closed rows are otherwise immutable (trg_Orders_BlockChangesOnClosed),
            // so the trigger is disabled for this one-time data fix and always
            // re-enabled, even if the update fails.
            migrationBuilder.Sql(@"
BEGIN TRY
    IF EXISTS (SELECT 1 FROM sys.triggers WHERE name = N'trg_Orders_BlockChangesOnClosed' AND parent_id = OBJECT_ID(N'Sales.Orders'))
        ALTER TABLE Sales.Orders DISABLE TRIGGER trg_Orders_BlockChangesOnClosed;

    UPDATE Sales.Orders
    SET BillNo = OrderNumber
    WHERE BillNo IS NULL
      AND Status IN (N'Paid', N'Cancelled')
      AND (OrderNumber LIKE N'SI-%' OR OrderNumber LIKE N'TI-%');
END TRY
BEGIN CATCH
    IF EXISTS (SELECT 1 FROM sys.triggers WHERE name = N'trg_Orders_BlockChangesOnClosed' AND parent_id = OBJECT_ID(N'Sales.Orders'))
        ALTER TABLE Sales.Orders ENABLE TRIGGER trg_Orders_BlockChangesOnClosed;
    THROW;
END CATCH;

IF EXISTS (SELECT 1 FROM sys.triggers WHERE name = N'trg_Orders_BlockChangesOnClosed' AND parent_id = OBJECT_ID(N'Sales.Orders'))
    ALTER TABLE Sales.Orders ENABLE TRIGGER trg_Orders_BlockChangesOnClosed;");

            migrationBuilder.CreateIndex(
                name: "IX_Orders_CompanyId_BillNo",
                schema: "Sales",
                table: "Orders",
                columns: new[] { "CompanyId", "BillNo" },
                unique: true,
                filter: "[BillNo] IS NOT NULL AND [IsDeleted] = 0");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_Orders_CompanyId_BillNo",
                schema: "Sales",
                table: "Orders");
        }
    }
}
