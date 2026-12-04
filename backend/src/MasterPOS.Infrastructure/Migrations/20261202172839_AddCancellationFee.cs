using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace MasterPOS.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class AddCancellationFee : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<decimal>(
                name: "CancellationFeeAmount",
                schema: "Hotel",
                table: "Reservations",
                type: "decimal(18,2)",
                precision: 18,
                scale: 2,
                nullable: false,
                defaultValue: 0m);

            migrationBuilder.AddCheckConstraint(
                name: "CK_Reservations_CancelFee",
                schema: "Hotel",
                table: "Reservations",
                sql: "[CancellationFeeAmount] >= 0");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropCheckConstraint(
                name: "CK_Reservations_CancelFee",
                schema: "Hotel",
                table: "Reservations");

            migrationBuilder.DropColumn(
                name: "CancellationFeeAmount",
                schema: "Hotel",
                table: "Reservations");
        }
    }
}
