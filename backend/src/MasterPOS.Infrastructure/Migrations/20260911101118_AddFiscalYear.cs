using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace MasterPOS.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class AddFiscalYear : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_BillSerialCounters_CompanyId_Key",
                schema: "Sales",
                table: "BillSerialCounters");

            migrationBuilder.AddColumn<Guid>(
                name: "FiscalYearId",
                schema: "Inventory",
                table: "StockTransfers",
                type: "uniqueidentifier",
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "FiscalYearId",
                schema: "Inventory",
                table: "StockAdjustments",
                type: "uniqueidentifier",
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "FiscalYearId",
                schema: "Purchase",
                table: "PurchaseReturns",
                type: "uniqueidentifier",
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "FiscalYearId",
                schema: "Purchase",
                table: "PurchaseInvoices",
                type: "uniqueidentifier",
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "FiscalYearId",
                schema: "Sales",
                table: "Orders",
                type: "uniqueidentifier",
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "FiscalYearId",
                schema: "Inventory",
                table: "OpeningStock",
                type: "uniqueidentifier",
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "FiscalYearId",
                schema: "Sales",
                table: "BillSerialCounters",
                type: "uniqueidentifier",
                nullable: false,
                defaultValue: new Guid("00000000-0000-0000-0000-000000000000"));

            migrationBuilder.CreateTable(
                name: "FiscalYears",
                schema: "Core",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false, defaultValueSql: "NEWSEQUENTIALID()"),
                    Label = table.Column<string>(type: "nvarchar(10)", maxLength: 10, nullable: false),
                    StartDate = table.Column<DateOnly>(type: "date", nullable: false),
                    EndDate = table.Column<DateOnly>(type: "date", nullable: false),
                    IsCurrent = table.Column<bool>(type: "bit", nullable: false, defaultValue: false),
                    CreatedAtUtc = table.Column<DateTime>(type: "datetime2(3)", nullable: false, defaultValueSql: "SYSUTCDATETIME()"),
                    CreatedByUserId = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    ModifiedAtUtc = table.Column<DateTime>(type: "datetime2(3)", nullable: true),
                    ModifiedByUserId = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    IsDeleted = table.Column<bool>(type: "bit", nullable: false, defaultValue: false),
                    CompanyId = table.Column<Guid>(type: "uniqueidentifier", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_FiscalYears", x => x.Id);
                    table.ForeignKey(
                        name: "FK_FiscalYears_Companies_CompanyId",
                        column: x => x.CompanyId,
                        principalSchema: "Core",
                        principalTable: "Companies",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_BillSerialCounters_CompanyId_Key_FiscalYearId",
                schema: "Sales",
                table: "BillSerialCounters",
                columns: new[] { "CompanyId", "Key", "FiscalYearId" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_BillSerialCounters_FiscalYearId",
                schema: "Sales",
                table: "BillSerialCounters",
                column: "FiscalYearId");

            migrationBuilder.CreateIndex(
                name: "IX_FiscalYears_CompanyId_Label",
                schema: "Core",
                table: "FiscalYears",
                columns: new[] { "CompanyId", "Label" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_FiscalYears_CompanyId_StartDate",
                schema: "Core",
                table: "FiscalYears",
                columns: new[] { "CompanyId", "StartDate" });

            // ──────────────────────────────────────────────────────────────
            // Data backfill:
            //  1) Seed two standard fiscal years per company (2083/84 + 2084/85)
            //  2) Re-assign every existing BillSerialCounter to the current FY
            //  3) Tag existing numbered documents with the correct FY by date
            // ──────────────────────────────────────────────────────────────
            migrationBuilder.Sql(@"
-- 1. Seed standard fiscal years for every company that has none yet.
--    2083/84  ≈ 17 Jul 2026 – 16 Jul 2027  (B.S. 2083 Ashadh-end → 2084 Ashadh-end)
--    2084/85  ≈ 17 Jul 2027 – 16 Jul 2028
INSERT Core.FiscalYears (Id, Label, StartDate, EndDate, IsCurrent, CompanyId, CreatedAtUtc, IsDeleted)
SELECT
    NEWID(),
    v.Label,
    v.StartDate,
    v.EndDate,
    v.IsCurrent,
    c.Id,
    SYSUTCDATETIME(),
    0
FROM Core.Companies c
CROSS JOIN (VALUES
    ('83/84', DATEFROMPARTS(2026,7,17), DATEFROMPARTS(2027,7,16), CAST(1 AS bit)),
    ('84/85', DATEFROMPARTS(2027,7,17), DATEFROMPARTS(2028,7,16), CAST(0 AS bit))
) AS v(Label, StartDate, EndDate, IsCurrent)
WHERE NOT EXISTS (SELECT 1 FROM Core.FiscalYears f WHERE f.CompanyId = c.Id);

-- 2. Assign existing BillSerialCounters to the current fiscal year (2083/84).
UPDATE c
SET c.FiscalYearId = fy.Id
FROM Sales.BillSerialCounters c
JOIN Core.FiscalYears fy
    ON fy.CompanyId = c.CompanyId
   AND fy.Label = '83/84'
WHERE c.FiscalYearId = '00000000-0000-0000-0000-000000000000';

-- 3. Backfill Orders (use ClosedAtUtc for closed orders, OpenedAtUtc for still-open ones).
UPDATE o
SET o.FiscalYearId = fy.Id
FROM Sales.Orders o
JOIN Core.FiscalYears fy
    ON fy.CompanyId = o.CompanyId
   AND CAST(COALESCE(o.ClosedAtUtc, o.OpenedAtUtc) AS date) BETWEEN fy.StartDate AND fy.EndDate
WHERE o.FiscalYearId IS NULL;

-- 4. Backfill PurchaseInvoices (InvoiceDate is a date-only column).
UPDATE p
SET p.FiscalYearId = fy.Id
FROM Purchase.PurchaseInvoices p
JOIN Core.FiscalYears fy
    ON fy.CompanyId = p.CompanyId
   AND p.InvoiceDate BETWEEN fy.StartDate AND fy.EndDate
WHERE p.FiscalYearId IS NULL;

-- 5. Backfill PurchaseReturns.
UPDATE r
SET r.FiscalYearId = fy.Id
FROM Purchase.PurchaseReturns r
JOIN Core.FiscalYears fy
    ON fy.CompanyId = r.CompanyId
   AND r.ReturnDate BETWEEN fy.StartDate AND fy.EndDate
WHERE r.FiscalYearId IS NULL;

-- 6. Backfill StockTransfers.
UPDATE t
SET t.FiscalYearId = fy.Id
FROM Inventory.StockTransfers t
JOIN Core.FiscalYears fy
    ON fy.CompanyId = t.CompanyId
   AND t.TransferDate BETWEEN fy.StartDate AND fy.EndDate
WHERE t.FiscalYearId IS NULL;

-- 7. Backfill StockAdjustments.
UPDATE a
SET a.FiscalYearId = fy.Id
FROM Inventory.StockAdjustments a
JOIN Core.FiscalYears fy
    ON fy.CompanyId = a.CompanyId
   AND a.AdjustmentDate BETWEEN fy.StartDate AND fy.EndDate
WHERE a.FiscalYearId IS NULL;

-- 8. Backfill OpeningStock vouchers.
UPDATE s
SET s.FiscalYearId = fy.Id
FROM Inventory.OpeningStock s
JOIN Core.FiscalYears fy
    ON fy.CompanyId = s.CompanyId
   AND s.OpeningDate BETWEEN fy.StartDate AND fy.EndDate
WHERE s.FiscalYearId IS NULL;
");

            migrationBuilder.AddForeignKey(
                name: "FK_BillSerialCounters_FiscalYears_FiscalYearId",
                schema: "Sales",
                table: "BillSerialCounters",
                column: "FiscalYearId",
                principalSchema: "Core",
                principalTable: "FiscalYears",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_BillSerialCounters_FiscalYears_FiscalYearId",
                schema: "Sales",
                table: "BillSerialCounters");

            migrationBuilder.DropTable(
                name: "FiscalYears",
                schema: "Core");

            migrationBuilder.DropIndex(
                name: "IX_BillSerialCounters_CompanyId_Key_FiscalYearId",
                schema: "Sales",
                table: "BillSerialCounters");

            migrationBuilder.DropIndex(
                name: "IX_BillSerialCounters_FiscalYearId",
                schema: "Sales",
                table: "BillSerialCounters");

            migrationBuilder.DropColumn(
                name: "FiscalYearId",
                schema: "Inventory",
                table: "StockTransfers");

            migrationBuilder.DropColumn(
                name: "FiscalYearId",
                schema: "Inventory",
                table: "StockAdjustments");

            migrationBuilder.DropColumn(
                name: "FiscalYearId",
                schema: "Purchase",
                table: "PurchaseReturns");

            migrationBuilder.DropColumn(
                name: "FiscalYearId",
                schema: "Purchase",
                table: "PurchaseInvoices");

            migrationBuilder.DropColumn(
                name: "FiscalYearId",
                schema: "Sales",
                table: "Orders");

            migrationBuilder.DropColumn(
                name: "FiscalYearId",
                schema: "Inventory",
                table: "OpeningStock");

            migrationBuilder.DropColumn(
                name: "FiscalYearId",
                schema: "Sales",
                table: "BillSerialCounters");

            migrationBuilder.CreateIndex(
                name: "IX_BillSerialCounters_CompanyId_Key",
                schema: "Sales",
                table: "BillSerialCounters",
                columns: new[] { "CompanyId", "Key" },
                unique: true);
        }
    }
}
