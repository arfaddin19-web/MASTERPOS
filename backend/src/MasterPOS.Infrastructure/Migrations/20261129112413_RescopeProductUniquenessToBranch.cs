using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace MasterPOS.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class RescopeProductUniquenessToBranch : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_Products_CompanyId_Barcode",
                schema: "Masters",
                table: "Products");

            migrationBuilder.DropIndex(
                name: "IX_Products_CompanyId_BranchId",
                schema: "Masters",
                table: "Products");

            migrationBuilder.DropIndex(
                name: "IX_Products_CompanyId_ItemCode",
                schema: "Masters",
                table: "Products");

            migrationBuilder.CreateIndex(
                name: "IX_Products_CompanyId_BranchId_Barcode",
                schema: "Masters",
                table: "Products",
                columns: new[] { "CompanyId", "BranchId", "Barcode" },
                unique: true,
                filter: "[Barcode] IS NOT NULL AND [IsDeleted] = 0");

            migrationBuilder.CreateIndex(
                name: "IX_Products_CompanyId_BranchId_ItemCode",
                schema: "Masters",
                table: "Products",
                columns: new[] { "CompanyId", "BranchId", "ItemCode" },
                unique: true,
                filter: "[IsDeleted] = 0");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_Products_CompanyId_BranchId_Barcode",
                schema: "Masters",
                table: "Products");

            migrationBuilder.DropIndex(
                name: "IX_Products_CompanyId_BranchId_ItemCode",
                schema: "Masters",
                table: "Products");

            migrationBuilder.CreateIndex(
                name: "IX_Products_CompanyId_Barcode",
                schema: "Masters",
                table: "Products",
                columns: new[] { "CompanyId", "Barcode" },
                unique: true,
                filter: "[Barcode] IS NOT NULL AND [IsDeleted] = 0");

            migrationBuilder.CreateIndex(
                name: "IX_Products_CompanyId_BranchId",
                schema: "Masters",
                table: "Products",
                columns: new[] { "CompanyId", "BranchId" });

            migrationBuilder.CreateIndex(
                name: "IX_Products_CompanyId_ItemCode",
                schema: "Masters",
                table: "Products",
                columns: new[] { "CompanyId", "ItemCode" },
                unique: true,
                filter: "[IsDeleted] = 0");
        }
    }
}
