using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace MasterPOS.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class AddChequeDeposit : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<DateTime>(
                name: "DepositedAtUtc",
                schema: "Accounting",
                table: "PartyPayments",
                type: "datetime2(3)",
                nullable: true);

            migrationBuilder.AddColumn<DateTime>(
                name: "DepositedAtUtc",
                schema: "Sales",
                table: "OrderPayments",
                type: "datetime2(3)",
                nullable: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "DepositedAtUtc",
                schema: "Accounting",
                table: "PartyPayments");

            migrationBuilder.DropColumn(
                name: "DepositedAtUtc",
                schema: "Sales",
                table: "OrderPayments");
        }
    }
}
