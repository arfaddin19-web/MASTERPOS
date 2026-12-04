using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace MasterPOS.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class AddChequePdcPayments : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropCheckConstraint(
                name: "CK_PartyPayments_PaymentMode",
                schema: "Accounting",
                table: "PartyPayments");

            migrationBuilder.DropCheckConstraint(
                name: "CK_OrderPayments_PaymentMode",
                schema: "Sales",
                table: "OrderPayments");

            migrationBuilder.AddColumn<string>(
                name: "ChequeBankName",
                schema: "Purchase",
                table: "PurchaseInvoices",
                type: "nvarchar(80)",
                maxLength: 80,
                nullable: true);

            migrationBuilder.AddColumn<DateOnly>(
                name: "ChequeDate",
                schema: "Purchase",
                table: "PurchaseInvoices",
                type: "date",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "ChequeNumber",
                schema: "Purchase",
                table: "PurchaseInvoices",
                type: "nvarchar(50)",
                maxLength: 50,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "ChequeBankName",
                schema: "Accounting",
                table: "PartyPayments",
                type: "nvarchar(80)",
                maxLength: 80,
                nullable: true);

            migrationBuilder.AddColumn<DateOnly>(
                name: "ChequeDate",
                schema: "Accounting",
                table: "PartyPayments",
                type: "date",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "ChequeNumber",
                schema: "Accounting",
                table: "PartyPayments",
                type: "nvarchar(50)",
                maxLength: 50,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "ChequeBankName",
                schema: "Sales",
                table: "OrderPayments",
                type: "nvarchar(80)",
                maxLength: 80,
                nullable: true);

            migrationBuilder.AddColumn<DateOnly>(
                name: "ChequeDate",
                schema: "Sales",
                table: "OrderPayments",
                type: "date",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "ChequeNumber",
                schema: "Sales",
                table: "OrderPayments",
                type: "nvarchar(50)",
                maxLength: 50,
                nullable: true);

            migrationBuilder.AddCheckConstraint(
                name: "CK_PartyPayments_PaymentMode",
                schema: "Accounting",
                table: "PartyPayments",
                sql: "[PaymentMode] IN (N'Cash', N'Card', N'eSewa', N'Khalti', N'BankTransfer', N'Cheque', N'Pdc')");

            migrationBuilder.AddCheckConstraint(
                name: "CK_OrderPayments_PaymentMode",
                schema: "Sales",
                table: "OrderPayments",
                sql: "[PaymentMode] IN (N'Cash', N'Card', N'eSewa', N'Khalti', N'BankTransfer', N'Cheque', N'Pdc')");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropCheckConstraint(
                name: "CK_PartyPayments_PaymentMode",
                schema: "Accounting",
                table: "PartyPayments");

            migrationBuilder.DropCheckConstraint(
                name: "CK_OrderPayments_PaymentMode",
                schema: "Sales",
                table: "OrderPayments");

            migrationBuilder.DropColumn(
                name: "ChequeBankName",
                schema: "Purchase",
                table: "PurchaseInvoices");

            migrationBuilder.DropColumn(
                name: "ChequeDate",
                schema: "Purchase",
                table: "PurchaseInvoices");

            migrationBuilder.DropColumn(
                name: "ChequeNumber",
                schema: "Purchase",
                table: "PurchaseInvoices");

            migrationBuilder.DropColumn(
                name: "ChequeBankName",
                schema: "Accounting",
                table: "PartyPayments");

            migrationBuilder.DropColumn(
                name: "ChequeDate",
                schema: "Accounting",
                table: "PartyPayments");

            migrationBuilder.DropColumn(
                name: "ChequeNumber",
                schema: "Accounting",
                table: "PartyPayments");

            migrationBuilder.DropColumn(
                name: "ChequeBankName",
                schema: "Sales",
                table: "OrderPayments");

            migrationBuilder.DropColumn(
                name: "ChequeDate",
                schema: "Sales",
                table: "OrderPayments");

            migrationBuilder.DropColumn(
                name: "ChequeNumber",
                schema: "Sales",
                table: "OrderPayments");

            migrationBuilder.AddCheckConstraint(
                name: "CK_PartyPayments_PaymentMode",
                schema: "Accounting",
                table: "PartyPayments",
                sql: "[PaymentMode] IN (N'Cash', N'Card', N'eSewa', N'Khalti', N'BankTransfer')");

            migrationBuilder.AddCheckConstraint(
                name: "CK_OrderPayments_PaymentMode",
                schema: "Sales",
                table: "OrderPayments",
                sql: "[PaymentMode] IN (N'Cash', N'Card', N'eSewa', N'Khalti', N'BankTransfer')");
        }
    }
}
