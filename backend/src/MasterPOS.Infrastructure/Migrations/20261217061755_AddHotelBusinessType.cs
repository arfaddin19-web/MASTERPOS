using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace MasterPOS.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class AddHotelBusinessType : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropCheckConstraint(
                name: "CK_Companies_BusinessType",
                schema: "Core",
                table: "Companies");

            migrationBuilder.AddCheckConstraint(
                name: "CK_Companies_BusinessType",
                schema: "Core",
                table: "Companies",
                sql: "[BusinessType] IN (N'Cafe', N'Trading', N'Hotel')");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropCheckConstraint(
                name: "CK_Companies_BusinessType",
                schema: "Core",
                table: "Companies");

            migrationBuilder.AddCheckConstraint(
                name: "CK_Companies_BusinessType",
                schema: "Core",
                table: "Companies",
                sql: "[BusinessType] IN (N'Cafe', N'Trading')");
        }
    }
}
