using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace MasterPOS.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class AddInvoicePrintCount : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<int>(
                name: "InvoicePrintCount",
                schema: "Sales",
                table: "Orders",
                type: "int",
                nullable: false,
                defaultValue: 0);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "InvoicePrintCount",
                schema: "Sales",
                table: "Orders");
        }
    }
}
