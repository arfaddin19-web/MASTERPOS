using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace MasterPOS.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class AddPurchaseDiscounts : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "DiscountType",
                schema: "Purchase",
                table: "PurchaseInvoices",
                type: "nvarchar(10)",
                maxLength: 10,
                nullable: false,
                defaultValue: "Amount");

            migrationBuilder.AddColumn<decimal>(
                name: "DiscountValue",
                schema: "Purchase",
                table: "PurchaseInvoices",
                type: "decimal(18,2)",
                precision: 18,
                scale: 2,
                nullable: false,
                defaultValue: 0m);

            migrationBuilder.AddColumn<string>(
                name: "DiscountType",
                schema: "Purchase",
                table: "PurchaseInvoiceLines",
                type: "nvarchar(10)",
                maxLength: 10,
                nullable: false,
                defaultValue: "Rate");

            migrationBuilder.AddColumn<decimal>(
                name: "DiscountValue",
                schema: "Purchase",
                table: "PurchaseInvoiceLines",
                type: "decimal(18,2)",
                precision: 18,
                scale: 2,
                nullable: false,
                defaultValue: 0m);

            migrationBuilder.Sql(
                "UPDATE [Purchase].[PurchaseInvoiceLines] SET [DiscountValue] = [DiscountPercent] " +
                "WHERE [DiscountValue] = 0 AND [DiscountPercent] <> 0");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "DiscountType",
                schema: "Purchase",
                table: "PurchaseInvoices");

            migrationBuilder.DropColumn(
                name: "DiscountValue",
                schema: "Purchase",
                table: "PurchaseInvoices");

            migrationBuilder.DropColumn(
                name: "DiscountType",
                schema: "Purchase",
                table: "PurchaseInvoiceLines");

            migrationBuilder.DropColumn(
                name: "DiscountValue",
                schema: "Purchase",
                table: "PurchaseInvoiceLines");
        }
    }
}
