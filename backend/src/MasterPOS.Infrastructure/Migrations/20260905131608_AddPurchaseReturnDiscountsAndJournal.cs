using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace MasterPOS.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class AddPurchaseReturnDiscountsAndJournal : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "BillType",
                schema: "Purchase",
                table: "PurchaseReturns",
                type: "nvarchar(10)",
                maxLength: 10,
                nullable: false,
                defaultValue: "Vat");

            migrationBuilder.AddColumn<decimal>(
                name: "DiscountAmount",
                schema: "Purchase",
                table: "PurchaseReturns",
                type: "decimal(18,2)",
                precision: 18,
                scale: 2,
                nullable: false,
                defaultValue: 0m);

            migrationBuilder.AddColumn<string>(
                name: "DiscountType",
                schema: "Purchase",
                table: "PurchaseReturns",
                type: "nvarchar(10)",
                maxLength: 10,
                nullable: false,
                defaultValue: "Amount");

            migrationBuilder.AddColumn<decimal>(
                name: "DiscountValue",
                schema: "Purchase",
                table: "PurchaseReturns",
                type: "decimal(18,2)",
                precision: 18,
                scale: 2,
                nullable: false,
                defaultValue: 0m);

            migrationBuilder.AddColumn<Guid>(
                name: "JournalEntryId",
                schema: "Purchase",
                table: "PurchaseReturns",
                type: "uniqueidentifier",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "ReturnDateBs",
                schema: "Purchase",
                table: "PurchaseReturns",
                type: "nvarchar(16)",
                maxLength: 16,
                nullable: true);

            migrationBuilder.AddColumn<decimal>(
                name: "RoundOffAmount",
                schema: "Purchase",
                table: "PurchaseReturns",
                type: "decimal(18,2)",
                precision: 18,
                scale: 2,
                nullable: false,
                defaultValue: 0m);

            migrationBuilder.AddColumn<decimal>(
                name: "DiscountPercent",
                schema: "Purchase",
                table: "PurchaseReturnLines",
                type: "decimal(5,2)",
                precision: 5,
                scale: 2,
                nullable: false,
                defaultValue: 0m);

            migrationBuilder.AddColumn<string>(
                name: "DiscountType",
                schema: "Purchase",
                table: "PurchaseReturnLines",
                type: "nvarchar(10)",
                maxLength: 10,
                nullable: false,
                defaultValue: "Rate");

            migrationBuilder.AddColumn<decimal>(
                name: "DiscountValue",
                schema: "Purchase",
                table: "PurchaseReturnLines",
                type: "decimal(18,2)",
                precision: 18,
                scale: 2,
                nullable: false,
                defaultValue: 0m);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "BillType",
                schema: "Purchase",
                table: "PurchaseReturns");

            migrationBuilder.DropColumn(
                name: "DiscountAmount",
                schema: "Purchase",
                table: "PurchaseReturns");

            migrationBuilder.DropColumn(
                name: "DiscountType",
                schema: "Purchase",
                table: "PurchaseReturns");

            migrationBuilder.DropColumn(
                name: "DiscountValue",
                schema: "Purchase",
                table: "PurchaseReturns");

            migrationBuilder.DropColumn(
                name: "JournalEntryId",
                schema: "Purchase",
                table: "PurchaseReturns");

            migrationBuilder.DropColumn(
                name: "ReturnDateBs",
                schema: "Purchase",
                table: "PurchaseReturns");

            migrationBuilder.DropColumn(
                name: "RoundOffAmount",
                schema: "Purchase",
                table: "PurchaseReturns");

            migrationBuilder.DropColumn(
                name: "DiscountPercent",
                schema: "Purchase",
                table: "PurchaseReturnLines");

            migrationBuilder.DropColumn(
                name: "DiscountType",
                schema: "Purchase",
                table: "PurchaseReturnLines");

            migrationBuilder.DropColumn(
                name: "DiscountValue",
                schema: "Purchase",
                table: "PurchaseReturnLines");
        }
    }
}
