using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace MasterPOS.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class AddBranchToMasters : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_ChartOfAccounts_CompanyId",
                schema: "Masters",
                table: "ChartOfAccounts");

            migrationBuilder.AddColumn<Guid>(
                name: "BranchId",
                schema: "Masters",
                table: "Products",
                type: "uniqueidentifier",
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "BranchId",
                schema: "Masters",
                table: "Parties",
                type: "uniqueidentifier",
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "BranchId",
                schema: "Masters",
                table: "ChartOfAccounts",
                type: "uniqueidentifier",
                nullable: true);

            migrationBuilder.CreateIndex(
                name: "IX_Products_CompanyId_BranchId",
                schema: "Masters",
                table: "Products",
                columns: new[] { "CompanyId", "BranchId" });

            migrationBuilder.CreateIndex(
                name: "IX_Parties_CompanyId_BranchId",
                schema: "Masters",
                table: "Parties",
                columns: new[] { "CompanyId", "BranchId" });

            migrationBuilder.CreateIndex(
                name: "IX_ChartOfAccounts_CompanyId_BranchId",
                schema: "Masters",
                table: "ChartOfAccounts",
                columns: new[] { "CompanyId", "BranchId" });

            // BACKFILL: every existing item, party and ledger belongs to the
            // branch the business was set up with (the primary one). Without
            // this they would stay NULL = "shared", which for the
            // branch-as-mini-company model means branch B still sees branch
            // A's whole catalogue — exactly the complaint this feature
            // exists to fix. A company with no branch at all keeps NULL
            // (shared), which is the safe reading: visible, never hidden.
            migrationBuilder.Sql(@"
UPDATE x SET x.BranchId = (
    SELECT TOP (1) b.Id FROM Core.Branches b
    WHERE b.CompanyId = x.CompanyId AND b.IsDeleted = 0
    ORDER BY CASE WHEN b.IsPrimary = 1 THEN 0 ELSE 1 END, b.CreatedAtUtc)
FROM Masters.Products x
WHERE x.BranchId IS NULL;

UPDATE x SET x.BranchId = (
    SELECT TOP (1) b.Id FROM Core.Branches b
    WHERE b.CompanyId = x.CompanyId AND b.IsDeleted = 0
    ORDER BY CASE WHEN b.IsPrimary = 1 THEN 0 ELSE 1 END, b.CreatedAtUtc)
FROM Masters.Parties x
WHERE x.BranchId IS NULL;

UPDATE x SET x.BranchId = (
    SELECT TOP (1) b.Id FROM Core.Branches b
    WHERE b.CompanyId = x.CompanyId AND b.IsDeleted = 0
    ORDER BY CASE WHEN b.IsPrimary = 1 THEN 0 ELSE 1 END, b.CreatedAtUtc)
FROM Masters.ChartOfAccounts x
WHERE x.BranchId IS NULL;
");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_Products_CompanyId_BranchId",
                schema: "Masters",
                table: "Products");

            migrationBuilder.DropIndex(
                name: "IX_Parties_CompanyId_BranchId",
                schema: "Masters",
                table: "Parties");

            migrationBuilder.DropIndex(
                name: "IX_ChartOfAccounts_CompanyId_BranchId",
                schema: "Masters",
                table: "ChartOfAccounts");

            migrationBuilder.DropColumn(
                name: "BranchId",
                schema: "Masters",
                table: "Products");

            migrationBuilder.DropColumn(
                name: "BranchId",
                schema: "Masters",
                table: "Parties");

            migrationBuilder.DropColumn(
                name: "BranchId",
                schema: "Masters",
                table: "ChartOfAccounts");

            migrationBuilder.CreateIndex(
                name: "IX_ChartOfAccounts_CompanyId",
                schema: "Masters",
                table: "ChartOfAccounts",
                column: "CompanyId");
        }
    }
}
