using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace MasterPOS.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class AddStockSettlementVoucher : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropCheckConstraint(
                name: "CK_StockLedgerEntries_ReferenceType",
                schema: "Inventory",
                table: "StockLedgerEntries");

            migrationBuilder.CreateTable(
                name: "StockSettlements",
                schema: "Inventory",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false, defaultValueSql: "NEWSEQUENTIALID()"),
                    BranchId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    SettlementNumber = table.Column<string>(type: "nvarchar(30)", maxLength: 30, nullable: false),
                    WarehouseId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    SettlementDate = table.Column<DateOnly>(type: "date", nullable: false),
                    SettlementDateBs = table.Column<string>(type: "nvarchar(10)", maxLength: 10, nullable: true),
                    Reason = table.Column<string>(type: "nvarchar(30)", maxLength: 30, nullable: true),
                    Narration = table.Column<string>(type: "nvarchar(500)", maxLength: 500, nullable: true),
                    Status = table.Column<string>(type: "nvarchar(20)", maxLength: 20, nullable: false),
                    FiscalYearId = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    CreatedAtUtc = table.Column<DateTime>(type: "datetime2(3)", nullable: false, defaultValueSql: "SYSUTCDATETIME()"),
                    CreatedByUserId = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    ModifiedAtUtc = table.Column<DateTime>(type: "datetime2(3)", nullable: true),
                    ModifiedByUserId = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    IsDeleted = table.Column<bool>(type: "bit", nullable: false, defaultValue: false),
                    CompanyId = table.Column<Guid>(type: "uniqueidentifier", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_StockSettlements", x => x.Id);
                    table.CheckConstraint("CK_StockSettlements_Status", "[Status] IN (N'Posted')");
                    table.ForeignKey(
                        name: "FK_StockSettlements_Branches_BranchId",
                        column: x => x.BranchId,
                        principalSchema: "Core",
                        principalTable: "Branches",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_StockSettlements_Companies_CompanyId",
                        column: x => x.CompanyId,
                        principalSchema: "Core",
                        principalTable: "Companies",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_StockSettlements_Warehouses_WarehouseId",
                        column: x => x.WarehouseId,
                        principalSchema: "Masters",
                        principalTable: "Warehouses",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "StockSettlementLines",
                schema: "Inventory",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false, defaultValueSql: "NEWSEQUENTIALID()"),
                    StockSettlementId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    ProductId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    SystemQuantity = table.Column<decimal>(type: "decimal(18,3)", precision: 18, scale: 3, nullable: false),
                    WriteOffQuantity = table.Column<decimal>(type: "decimal(18,3)", precision: 18, scale: 3, nullable: false),
                    CreatedAtUtc = table.Column<DateTime>(type: "datetime2", nullable: false),
                    CreatedByUserId = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    ModifiedAtUtc = table.Column<DateTime>(type: "datetime2", nullable: true),
                    ModifiedByUserId = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    IsDeleted = table.Column<bool>(type: "bit", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_StockSettlementLines", x => x.Id);
                    table.ForeignKey(
                        name: "FK_StockSettlementLines_Products_ProductId",
                        column: x => x.ProductId,
                        principalSchema: "Masters",
                        principalTable: "Products",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_StockSettlementLines_StockSettlements_StockSettlementId",
                        column: x => x.StockSettlementId,
                        principalSchema: "Inventory",
                        principalTable: "StockSettlements",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.AddCheckConstraint(
                name: "CK_StockLedgerEntries_ReferenceType",
                schema: "Inventory",
                table: "StockLedgerEntries",
                sql: "[ReferenceType] IN (N'PurchaseInvoice', N'PurchaseReturn', N'Order', N'SalesReturn', N'Adjustment', N'TransferOut', N'TransferIn', N'OpeningStock', N'Settlement')");

            migrationBuilder.CreateIndex(
                name: "IX_StockSettlementLines_ProductId",
                schema: "Inventory",
                table: "StockSettlementLines",
                column: "ProductId");

            migrationBuilder.CreateIndex(
                name: "IX_StockSettlementLines_StockSettlementId",
                schema: "Inventory",
                table: "StockSettlementLines",
                column: "StockSettlementId");

            migrationBuilder.CreateIndex(
                name: "IX_StockSettlements_BranchId",
                schema: "Inventory",
                table: "StockSettlements",
                column: "BranchId");

            migrationBuilder.CreateIndex(
                name: "IX_StockSettlements_CompanyId_SettlementNumber",
                schema: "Inventory",
                table: "StockSettlements",
                columns: new[] { "CompanyId", "SettlementNumber" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_StockSettlements_CompanyId_Status",
                schema: "Inventory",
                table: "StockSettlements",
                columns: new[] { "CompanyId", "Status" },
                filter: "[IsDeleted] = 0");

            migrationBuilder.CreateIndex(
                name: "IX_StockSettlements_WarehouseId",
                schema: "Inventory",
                table: "StockSettlements",
                column: "WarehouseId");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "StockSettlementLines",
                schema: "Inventory");

            migrationBuilder.DropTable(
                name: "StockSettlements",
                schema: "Inventory");

            migrationBuilder.DropCheckConstraint(
                name: "CK_StockLedgerEntries_ReferenceType",
                schema: "Inventory",
                table: "StockLedgerEntries");

            migrationBuilder.AddCheckConstraint(
                name: "CK_StockLedgerEntries_ReferenceType",
                schema: "Inventory",
                table: "StockLedgerEntries",
                sql: "[ReferenceType] IN (N'PurchaseInvoice', N'PurchaseReturn', N'Order', N'SalesReturn', N'Adjustment', N'TransferOut', N'TransferIn', N'OpeningStock')");
        }
    }
}
