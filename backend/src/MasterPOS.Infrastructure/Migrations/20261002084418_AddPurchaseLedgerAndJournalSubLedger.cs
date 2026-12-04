using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace MasterPOS.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class AddPurchaseLedgerAndJournalSubLedger : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<Guid>(
                name: "LedgerAccountId",
                schema: "Purchase",
                table: "PurchaseInvoices",
                type: "uniqueidentifier",
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "SubLedgerId",
                schema: "Purchase",
                table: "PurchaseInvoices",
                type: "uniqueidentifier",
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "SubLedgerAccountId",
                schema: "Accounting",
                table: "JournalEntryLines",
                type: "uniqueidentifier",
                nullable: true);

            migrationBuilder.CreateIndex(
                name: "IX_PurchaseInvoices_LedgerAccountId",
                schema: "Purchase",
                table: "PurchaseInvoices",
                column: "LedgerAccountId");

            migrationBuilder.CreateIndex(
                name: "IX_PurchaseInvoices_SubLedgerId",
                schema: "Purchase",
                table: "PurchaseInvoices",
                column: "SubLedgerId");

            migrationBuilder.CreateIndex(
                name: "IX_JournalEntryLines_SubLedgerAccountId",
                schema: "Accounting",
                table: "JournalEntryLines",
                column: "SubLedgerAccountId");

            migrationBuilder.AddForeignKey(
                name: "FK_JournalEntryLines_ChartOfAccounts_SubLedgerAccountId",
                schema: "Accounting",
                table: "JournalEntryLines",
                column: "SubLedgerAccountId",
                principalSchema: "Masters",
                principalTable: "ChartOfAccounts",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.AddForeignKey(
                name: "FK_PurchaseInvoices_ChartOfAccounts_LedgerAccountId",
                schema: "Purchase",
                table: "PurchaseInvoices",
                column: "LedgerAccountId",
                principalSchema: "Masters",
                principalTable: "ChartOfAccounts",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.AddForeignKey(
                name: "FK_PurchaseInvoices_ChartOfAccounts_SubLedgerId",
                schema: "Purchase",
                table: "PurchaseInvoices",
                column: "SubLedgerId",
                principalSchema: "Masters",
                principalTable: "ChartOfAccounts",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_JournalEntryLines_ChartOfAccounts_SubLedgerAccountId",
                schema: "Accounting",
                table: "JournalEntryLines");

            migrationBuilder.DropForeignKey(
                name: "FK_PurchaseInvoices_ChartOfAccounts_LedgerAccountId",
                schema: "Purchase",
                table: "PurchaseInvoices");

            migrationBuilder.DropForeignKey(
                name: "FK_PurchaseInvoices_ChartOfAccounts_SubLedgerId",
                schema: "Purchase",
                table: "PurchaseInvoices");

            migrationBuilder.DropIndex(
                name: "IX_PurchaseInvoices_LedgerAccountId",
                schema: "Purchase",
                table: "PurchaseInvoices");

            migrationBuilder.DropIndex(
                name: "IX_PurchaseInvoices_SubLedgerId",
                schema: "Purchase",
                table: "PurchaseInvoices");

            migrationBuilder.DropIndex(
                name: "IX_JournalEntryLines_SubLedgerAccountId",
                schema: "Accounting",
                table: "JournalEntryLines");

            migrationBuilder.DropColumn(
                name: "LedgerAccountId",
                schema: "Purchase",
                table: "PurchaseInvoices");

            migrationBuilder.DropColumn(
                name: "SubLedgerId",
                schema: "Purchase",
                table: "PurchaseInvoices");

            migrationBuilder.DropColumn(
                name: "SubLedgerAccountId",
                schema: "Accounting",
                table: "JournalEntryLines");
        }
    }
}
