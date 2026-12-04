using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace MasterPOS.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class AddPurchaseModeAndExpenseAccounts : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "Mode",
                schema: "Purchase",
                table: "PurchaseReturns",
                type: "nvarchar(12)",
                maxLength: 12,
                nullable: false,
                defaultValue: "Trading");

            migrationBuilder.AlterColumn<Guid>(
                name: "ProductId",
                schema: "Purchase",
                table: "PurchaseReturnLines",
                type: "uniqueidentifier",
                nullable: true,
                oldClrType: typeof(Guid),
                oldType: "uniqueidentifier");

            migrationBuilder.AddColumn<Guid>(
                name: "AccountId",
                schema: "Purchase",
                table: "PurchaseReturnLines",
                type: "uniqueidentifier",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "Description",
                schema: "Purchase",
                table: "PurchaseReturnLines",
                type: "nvarchar(500)",
                maxLength: 500,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "Mode",
                schema: "Purchase",
                table: "PurchaseInvoices",
                type: "nvarchar(12)",
                maxLength: 12,
                nullable: false,
                defaultValue: "Trading");

            migrationBuilder.AlterColumn<Guid>(
                name: "ProductId",
                schema: "Purchase",
                table: "PurchaseInvoiceLines",
                type: "uniqueidentifier",
                nullable: true,
                oldClrType: typeof(Guid),
                oldType: "uniqueidentifier");

            migrationBuilder.AddColumn<Guid>(
                name: "AccountId",
                schema: "Purchase",
                table: "PurchaseInvoiceLines",
                type: "uniqueidentifier",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "Description",
                schema: "Purchase",
                table: "PurchaseInvoiceLines",
                type: "nvarchar(500)",
                maxLength: 500,
                nullable: true);

            migrationBuilder.CreateIndex(
                name: "IX_PurchaseReturnLines_AccountId",
                schema: "Purchase",
                table: "PurchaseReturnLines",
                column: "AccountId");

            migrationBuilder.CreateIndex(
                name: "IX_PurchaseInvoiceLines_AccountId",
                schema: "Purchase",
                table: "PurchaseInvoiceLines",
                column: "AccountId");

            migrationBuilder.AddForeignKey(
                name: "FK_PurchaseInvoiceLines_ChartOfAccounts_AccountId",
                schema: "Purchase",
                table: "PurchaseInvoiceLines",
                column: "AccountId",
                principalSchema: "Masters",
                principalTable: "ChartOfAccounts",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.AddForeignKey(
                name: "FK_PurchaseReturnLines_ChartOfAccounts_AccountId",
                schema: "Purchase",
                table: "PurchaseReturnLines",
                column: "AccountId",
                principalSchema: "Masters",
                principalTable: "ChartOfAccounts",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_PurchaseInvoiceLines_ChartOfAccounts_AccountId",
                schema: "Purchase",
                table: "PurchaseInvoiceLines");

            migrationBuilder.DropForeignKey(
                name: "FK_PurchaseReturnLines_ChartOfAccounts_AccountId",
                schema: "Purchase",
                table: "PurchaseReturnLines");

            migrationBuilder.DropIndex(
                name: "IX_PurchaseReturnLines_AccountId",
                schema: "Purchase",
                table: "PurchaseReturnLines");

            migrationBuilder.DropIndex(
                name: "IX_PurchaseInvoiceLines_AccountId",
                schema: "Purchase",
                table: "PurchaseInvoiceLines");

            migrationBuilder.DropColumn(
                name: "Mode",
                schema: "Purchase",
                table: "PurchaseReturns");

            migrationBuilder.DropColumn(
                name: "AccountId",
                schema: "Purchase",
                table: "PurchaseReturnLines");

            migrationBuilder.DropColumn(
                name: "Description",
                schema: "Purchase",
                table: "PurchaseReturnLines");

            migrationBuilder.DropColumn(
                name: "Mode",
                schema: "Purchase",
                table: "PurchaseInvoices");

            migrationBuilder.DropColumn(
                name: "AccountId",
                schema: "Purchase",
                table: "PurchaseInvoiceLines");

            migrationBuilder.DropColumn(
                name: "Description",
                schema: "Purchase",
                table: "PurchaseInvoiceLines");

            migrationBuilder.AlterColumn<Guid>(
                name: "ProductId",
                schema: "Purchase",
                table: "PurchaseReturnLines",
                type: "uniqueidentifier",
                nullable: false,
                defaultValue: new Guid("00000000-0000-0000-0000-000000000000"),
                oldClrType: typeof(Guid),
                oldType: "uniqueidentifier",
                oldNullable: true);

            migrationBuilder.AlterColumn<Guid>(
                name: "ProductId",
                schema: "Purchase",
                table: "PurchaseInvoiceLines",
                type: "uniqueidentifier",
                nullable: false,
                defaultValue: new Guid("00000000-0000-0000-0000-000000000000"),
                oldClrType: typeof(Guid),
                oldType: "uniqueidentifier",
                oldNullable: true);
        }
    }
}
