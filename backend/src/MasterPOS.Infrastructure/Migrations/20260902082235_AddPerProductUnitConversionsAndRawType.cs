using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace MasterPOS.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class AddPerProductUnitConversionsAndRawType : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropCheckConstraint(
                name: "CK_Products_ProductType",
                schema: "Masters",
                table: "Products");

            migrationBuilder.AddColumn<bool>(
                name: "IsRecipe",
                schema: "Masters",
                table: "Products",
                type: "bit",
                nullable: false,
                defaultValue: false);

            migrationBuilder.CreateTable(
                name: "ProductUnitConversions",
                schema: "Masters",
                columns: table => new
                {
                    ProductId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    UnitId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    Factor = table.Column<decimal>(type: "decimal(18,3)", precision: 18, scale: 3, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ProductUnitConversions", x => new { x.ProductId, x.UnitId });
                    table.CheckConstraint("CK_ProductUnitConversions_Factor", "[Factor] > 0");
                    table.ForeignKey(
                        name: "FK_ProductUnitConversions_Products_ProductId",
                        column: x => x.ProductId,
                        principalSchema: "Masters",
                        principalTable: "Products",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_ProductUnitConversions_Units_UnitId",
                        column: x => x.UnitId,
                        principalSchema: "Masters",
                        principalTable: "Units",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            // Merge the old "Recipe" type into "Service": any existing Recipe
            // becomes a Service-Recipes item (IsRecipe = 1). Must run before the
            // CHECK constraint below is re-added, which no longer allows 'Recipe'.
            migrationBuilder.Sql(
                "UPDATE [Masters].[Products] SET [ProductType] = N'Service', [IsRecipe] = 1 WHERE [ProductType] = N'Recipe';");

            migrationBuilder.AddCheckConstraint(
                name: "CK_Products_ProductType",
                schema: "Masters",
                table: "Products",
                sql: "[ProductType] IN (N'Inventory', N'Service', N'Consumable', N'Raw')");

            migrationBuilder.CreateIndex(
                name: "IX_ProductUnitConversions_UnitId",
                schema: "Masters",
                table: "ProductUnitConversions",
                column: "UnitId");
        }
        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "ProductUnitConversions",
                schema: "Masters");

            migrationBuilder.DropCheckConstraint(
                name: "CK_Products_ProductType",
                schema: "Masters",
                table: "Products");

            migrationBuilder.DropColumn(
                name: "IsRecipe",
                schema: "Masters",
                table: "Products");

            migrationBuilder.AddCheckConstraint(
                name: "CK_Products_ProductType",
                schema: "Masters",
                table: "Products",
                sql: "[ProductType] IN (N'Inventory', N'Service', N'Recipe', N'Consumable')");
        }
    }
}
