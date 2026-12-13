using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace MasterPOS.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class AddHotelBillingSettings : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            // NOTE: the model diff also carried Web.PaymentAttempts.QrPayload and
            // Web.Orders.DeliveryFee (Checkout v2, committed without a migration
            // and already applied to the databases by manual DDL) — they are
            // deliberately NOT added here, the columns exist. Only the hotel
            // billing columns are new.
            migrationBuilder.AddColumn<bool>(
                name: "MinibarCheckRequired",
                schema: "Core",
                table: "Companies",
                type: "bit",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<decimal>(
                name: "ServiceChargePercent",
                schema: "Core",
                table: "Companies",
                type: "decimal(18,2)",
                nullable: false,
                defaultValue: 0m);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "MinibarCheckRequired",
                schema: "Core",
                table: "Companies");

            migrationBuilder.DropColumn(
                name: "ServiceChargePercent",
                schema: "Core",
                table: "Companies");
        }
    }
}
