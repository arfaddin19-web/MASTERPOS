using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace MasterPOS.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class AddSalesReturnCustomerSnapshot : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "CustomerAddress",
                schema: "Sales",
                table: "SalesReturns",
                type: "nvarchar(200)",
                maxLength: 200,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "CustomerPhone",
                schema: "Sales",
                table: "SalesReturns",
                type: "nvarchar(30)",
                maxLength: 30,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "CustomerVatOrPanNumber",
                schema: "Sales",
                table: "SalesReturns",
                type: "nvarchar(30)",
                maxLength: 30,
                nullable: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "CustomerAddress",
                schema: "Sales",
                table: "SalesReturns");

            migrationBuilder.DropColumn(
                name: "CustomerPhone",
                schema: "Sales",
                table: "SalesReturns");

            migrationBuilder.DropColumn(
                name: "CustomerVatOrPanNumber",
                schema: "Sales",
                table: "SalesReturns");
        }
    }
}
