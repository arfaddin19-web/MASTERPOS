using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace MasterPOS.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class AddCbmsEbillingSync : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<int>(
                name: "CbmsRetryCount",
                schema: "Sales",
                table: "SalesReturns",
                type: "int",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.AddColumn<string>(
                name: "CbmsSyncError",
                schema: "Sales",
                table: "SalesReturns",
                type: "nvarchar(max)",
                nullable: true);

            migrationBuilder.AddColumn<bool>(
                name: "CbmsSynced",
                schema: "Sales",
                table: "SalesReturns",
                type: "bit",
                nullable: true);

            migrationBuilder.AddColumn<DateTime>(
                name: "CbmsSyncedAtUtc",
                schema: "Sales",
                table: "SalesReturns",
                type: "datetime2",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "CbmsRetryCount",
                schema: "Sales",
                table: "Orders",
                type: "int",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.AddColumn<string>(
                name: "CbmsSyncError",
                schema: "Sales",
                table: "Orders",
                type: "nvarchar(max)",
                nullable: true);

            migrationBuilder.AddColumn<bool>(
                name: "CbmsSynced",
                schema: "Sales",
                table: "Orders",
                type: "bit",
                nullable: true);

            migrationBuilder.AddColumn<DateTime>(
                name: "CbmsSyncedAtUtc",
                schema: "Sales",
                table: "Orders",
                type: "datetime2",
                nullable: true);

            migrationBuilder.AddColumn<bool>(
                name: "CbmsEnabled",
                schema: "Core",
                table: "Companies",
                type: "bit",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<string>(
                name: "CbmsPassword",
                schema: "Core",
                table: "Companies",
                type: "nvarchar(max)",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "CbmsSellerPan",
                schema: "Core",
                table: "Companies",
                type: "nvarchar(max)",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "CbmsUsername",
                schema: "Core",
                table: "Companies",
                type: "nvarchar(max)",
                nullable: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "CbmsRetryCount",
                schema: "Sales",
                table: "SalesReturns");

            migrationBuilder.DropColumn(
                name: "CbmsSyncError",
                schema: "Sales",
                table: "SalesReturns");

            migrationBuilder.DropColumn(
                name: "CbmsSynced",
                schema: "Sales",
                table: "SalesReturns");

            migrationBuilder.DropColumn(
                name: "CbmsSyncedAtUtc",
                schema: "Sales",
                table: "SalesReturns");

            migrationBuilder.DropColumn(
                name: "CbmsRetryCount",
                schema: "Sales",
                table: "Orders");

            migrationBuilder.DropColumn(
                name: "CbmsSyncError",
                schema: "Sales",
                table: "Orders");

            migrationBuilder.DropColumn(
                name: "CbmsSynced",
                schema: "Sales",
                table: "Orders");

            migrationBuilder.DropColumn(
                name: "CbmsSyncedAtUtc",
                schema: "Sales",
                table: "Orders");

            migrationBuilder.DropColumn(
                name: "CbmsEnabled",
                schema: "Core",
                table: "Companies");

            migrationBuilder.DropColumn(
                name: "CbmsPassword",
                schema: "Core",
                table: "Companies");

            migrationBuilder.DropColumn(
                name: "CbmsSellerPan",
                schema: "Core",
                table: "Companies");

            migrationBuilder.DropColumn(
                name: "CbmsUsername",
                schema: "Core",
                table: "Companies");
        }
    }
}
