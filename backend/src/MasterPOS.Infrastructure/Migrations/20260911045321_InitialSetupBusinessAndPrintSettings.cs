using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace MasterPOS.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class InitialSetupBusinessAndPrintSettings : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<bool>(
                name: "BillPrintingEnabled",
                schema: "Core",
                table: "Companies",
                type: "bit",
                nullable: false,
                defaultValue: true);

            migrationBuilder.AddColumn<bool>(
                name: "BillingEnabled",
                schema: "Core",
                table: "Companies",
                type: "bit",
                nullable: false,
                defaultValue: true);

            migrationBuilder.AddColumn<string>(
                name: "PanNumber",
                schema: "Core",
                table: "Companies",
                type: "nvarchar(max)",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "ReceiptFooterText",
                schema: "Core",
                table: "Companies",
                type: "nvarchar(max)",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "ReceiptFormat",
                schema: "Core",
                table: "Companies",
                type: "nvarchar(max)",
                nullable: false,
                defaultValue: "Thermal");

            migrationBuilder.AddColumn<bool>(
                name: "ReceiptShowAddress",
                schema: "Core",
                table: "Companies",
                type: "bit",
                nullable: false,
                defaultValue: true);

            migrationBuilder.AddColumn<bool>(
                name: "ReceiptShowPhone",
                schema: "Core",
                table: "Companies",
                type: "bit",
                nullable: false,
                defaultValue: true);

            migrationBuilder.AddColumn<bool>(
                name: "ReceiptShowVat",
                schema: "Core",
                table: "Companies",
                type: "bit",
                nullable: false,
                defaultValue: true);

            migrationBuilder.AddColumn<string>(
                name: "RegisteredName",
                schema: "Core",
                table: "Companies",
                type: "nvarchar(max)",
                nullable: true);

            migrationBuilder.AddColumn<bool>(
                name: "TdsEnabled",
                schema: "Core",
                table: "Companies",
                type: "bit",
                nullable: false,
                defaultValue: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "BillPrintingEnabled",
                schema: "Core",
                table: "Companies");

            migrationBuilder.DropColumn(
                name: "BillingEnabled",
                schema: "Core",
                table: "Companies");

            migrationBuilder.DropColumn(
                name: "PanNumber",
                schema: "Core",
                table: "Companies");

            migrationBuilder.DropColumn(
                name: "ReceiptFooterText",
                schema: "Core",
                table: "Companies");

            migrationBuilder.DropColumn(
                name: "ReceiptFormat",
                schema: "Core",
                table: "Companies");

            migrationBuilder.DropColumn(
                name: "ReceiptShowAddress",
                schema: "Core",
                table: "Companies");

            migrationBuilder.DropColumn(
                name: "ReceiptShowPhone",
                schema: "Core",
                table: "Companies");

            migrationBuilder.DropColumn(
                name: "ReceiptShowVat",
                schema: "Core",
                table: "Companies");

            migrationBuilder.DropColumn(
                name: "RegisteredName",
                schema: "Core",
                table: "Companies");

            migrationBuilder.DropColumn(
                name: "TdsEnabled",
                schema: "Core",
                table: "Companies");
        }
    }
}
