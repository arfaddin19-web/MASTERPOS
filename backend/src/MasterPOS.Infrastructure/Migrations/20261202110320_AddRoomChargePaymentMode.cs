using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace MasterPOS.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class AddRoomChargePaymentMode : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropCheckConstraint(
                name: "CK_OrderPayments_PaymentMode",
                schema: "Sales",
                table: "OrderPayments");

            migrationBuilder.AddCheckConstraint(
                name: "CK_OrderPayments_PaymentMode",
                schema: "Sales",
                table: "OrderPayments",
                sql: "[PaymentMode] IN (N'Cash', N'Card', N'eSewa', N'Khalti', N'BankTransfer', N'Fonepay', N'Cheque', N'Pdc', N'StaffCredit', N'Credit', N'RoomCharge')");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropCheckConstraint(
                name: "CK_OrderPayments_PaymentMode",
                schema: "Sales",
                table: "OrderPayments");

            migrationBuilder.AddCheckConstraint(
                name: "CK_OrderPayments_PaymentMode",
                schema: "Sales",
                table: "OrderPayments",
                sql: "[PaymentMode] IN (N'Cash', N'Card', N'eSewa', N'Khalti', N'BankTransfer', N'Fonepay', N'Cheque', N'Pdc', N'StaffCredit', N'Credit')");
        }
    }
}
