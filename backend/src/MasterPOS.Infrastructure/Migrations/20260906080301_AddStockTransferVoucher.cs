using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace MasterPOS.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class AddStockTransferVoucher : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_StockTransfers_Products_ProductId",
                schema: "Inventory",
                table: "StockTransfers");

            migrationBuilder.DropIndex(
                name: "IX_StockTransfers_CompanyId",
                schema: "Inventory",
                table: "StockTransfers");

            migrationBuilder.DropCheckConstraint(
                name: "CK_StockTransfers_Quantity",
                schema: "Inventory",
                table: "StockTransfers");

            migrationBuilder.DropCheckConstraint(
                name: "CK_StockTransfers_Status",
                schema: "Inventory",
                table: "StockTransfers");

            migrationBuilder.DropColumn(
                name: "Quantity",
                schema: "Inventory",
                table: "StockTransfers");

            migrationBuilder.RenameColumn(
                name: "ProductId",
                schema: "Inventory",
                table: "StockTransfers",
                newName: "BranchId");

            migrationBuilder.RenameIndex(
                name: "IX_StockTransfers_ProductId",
                schema: "Inventory",
                table: "StockTransfers",
                newName: "IX_StockTransfers_BranchId");

            migrationBuilder.AddColumn<string>(
                name: "Narration",
                schema: "Inventory",
                table: "StockTransfers",
                type: "nvarchar(500)",
                maxLength: 500,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "TransferDateBs",
                schema: "Inventory",
                table: "StockTransfers",
                type: "nvarchar(10)",
                maxLength: 10,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "TransferNumber",
                schema: "Inventory",
                table: "StockTransfers",
                type: "nvarchar(30)",
                maxLength: 30,
                nullable: false,
                defaultValue: "");

            migrationBuilder.CreateTable(
                name: "StockTransferLines",
                schema: "Inventory",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false, defaultValueSql: "NEWSEQUENTIALID()"),
                    StockTransferId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    ProductId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    UnitId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    Quantity = table.Column<decimal>(type: "decimal(18,3)", precision: 18, scale: 3, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_StockTransferLines", x => x.Id);
                    table.ForeignKey(
                        name: "FK_StockTransferLines_Products_ProductId",
                        column: x => x.ProductId,
                        principalSchema: "Masters",
                        principalTable: "Products",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_StockTransferLines_StockTransfers_StockTransferId",
                        column: x => x.StockTransferId,
                        principalSchema: "Inventory",
                        principalTable: "StockTransfers",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_StockTransferLines_Units_UnitId",
                        column: x => x.UnitId,
                        principalSchema: "Masters",
                        principalTable: "Units",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_StockTransfers_CompanyId_Status",
                schema: "Inventory",
                table: "StockTransfers",
                columns: new[] { "CompanyId", "Status" },
                filter: "[IsDeleted] = 0");

            migrationBuilder.CreateIndex(
                name: "IX_StockTransfers_CompanyId_TransferNumber",
                schema: "Inventory",
                table: "StockTransfers",
                columns: new[] { "CompanyId", "TransferNumber" },
                unique: true);

            migrationBuilder.AddCheckConstraint(
                name: "CK_StockTransfers_Status",
                schema: "Inventory",
                table: "StockTransfers",
                sql: "[Status] IN (N'Draft', N'InTransit', N'Completed', N'Cancelled')");

            migrationBuilder.CreateIndex(
                name: "IX_StockTransferLines_ProductId",
                schema: "Inventory",
                table: "StockTransferLines",
                column: "ProductId");

            migrationBuilder.CreateIndex(
                name: "IX_StockTransferLines_StockTransferId",
                schema: "Inventory",
                table: "StockTransferLines",
                column: "StockTransferId");

            migrationBuilder.CreateIndex(
                name: "IX_StockTransferLines_UnitId",
                schema: "Inventory",
                table: "StockTransferLines",
                column: "UnitId");

            migrationBuilder.AddForeignKey(
                name: "FK_StockTransfers_Branches_BranchId",
                schema: "Inventory",
                table: "StockTransfers",
                column: "BranchId",
                principalSchema: "Core",
                principalTable: "Branches",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_StockTransfers_Branches_BranchId",
                schema: "Inventory",
                table: "StockTransfers");

            migrationBuilder.DropTable(
                name: "StockTransferLines",
                schema: "Inventory");

            migrationBuilder.DropIndex(
                name: "IX_StockTransfers_CompanyId_Status",
                schema: "Inventory",
                table: "StockTransfers");

            migrationBuilder.DropIndex(
                name: "IX_StockTransfers_CompanyId_TransferNumber",
                schema: "Inventory",
                table: "StockTransfers");

            migrationBuilder.DropCheckConstraint(
                name: "CK_StockTransfers_Status",
                schema: "Inventory",
                table: "StockTransfers");

            migrationBuilder.DropColumn(
                name: "Narration",
                schema: "Inventory",
                table: "StockTransfers");

            migrationBuilder.DropColumn(
                name: "TransferDateBs",
                schema: "Inventory",
                table: "StockTransfers");

            migrationBuilder.DropColumn(
                name: "TransferNumber",
                schema: "Inventory",
                table: "StockTransfers");

            migrationBuilder.RenameColumn(
                name: "BranchId",
                schema: "Inventory",
                table: "StockTransfers",
                newName: "ProductId");

            migrationBuilder.RenameIndex(
                name: "IX_StockTransfers_BranchId",
                schema: "Inventory",
                table: "StockTransfers",
                newName: "IX_StockTransfers_ProductId");

            migrationBuilder.AddColumn<decimal>(
                name: "Quantity",
                schema: "Inventory",
                table: "StockTransfers",
                type: "decimal(18,3)",
                precision: 18,
                scale: 3,
                nullable: false,
                defaultValue: 0m);

            migrationBuilder.CreateIndex(
                name: "IX_StockTransfers_CompanyId",
                schema: "Inventory",
                table: "StockTransfers",
                column: "CompanyId");

            migrationBuilder.AddCheckConstraint(
                name: "CK_StockTransfers_Quantity",
                schema: "Inventory",
                table: "StockTransfers",
                sql: "[Quantity] > 0");

            migrationBuilder.AddCheckConstraint(
                name: "CK_StockTransfers_Status",
                schema: "Inventory",
                table: "StockTransfers",
                sql: "[Status] IN (N'Pending', N'Completed', N'Cancelled')");

            migrationBuilder.AddForeignKey(
                name: "FK_StockTransfers_Products_ProductId",
                schema: "Inventory",
                table: "StockTransfers",
                column: "ProductId",
                principalSchema: "Masters",
                principalTable: "Products",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);
        }
    }
}
