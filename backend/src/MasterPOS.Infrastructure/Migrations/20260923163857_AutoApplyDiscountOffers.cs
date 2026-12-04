using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace MasterPOS.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class AutoApplyDiscountOffers : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<bool>(
                name: "DiscountManagedByUser",
                schema: "Sales",
                table: "Orders",
                type: "bit",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<Guid>(
                name: "DiscountOfferId",
                schema: "Sales",
                table: "Orders",
                type: "uniqueidentifier",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "DiscountOfferName",
                schema: "Sales",
                table: "Orders",
                type: "nvarchar(max)",
                nullable: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "DiscountManagedByUser",
                schema: "Sales",
                table: "Orders");

            migrationBuilder.DropColumn(
                name: "DiscountOfferId",
                schema: "Sales",
                table: "Orders");

            migrationBuilder.DropColumn(
                name: "DiscountOfferName",
                schema: "Sales",
                table: "Orders");
        }
    }
}
