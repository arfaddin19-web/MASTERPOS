using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace MasterPOS.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class AddPrintJobCompanyId : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            // The NOT NULL add needs a fill value for rows that already exist;
            // Guid.Empty is only a placeholder — the backfill below immediately
            // reassigns them to the install's real company. Leaving them at
            // Guid.Empty would be silent data loss later: a tenant filter
            // matches on the company id, so an empty-owner job would never be
            // seen by the drainer and a queued slip would simply never print.
            migrationBuilder.AddColumn<Guid>(
                name: "CompanyId",
                table: "PrintJobs",
                type: "uniqueidentifier",
                nullable: false,
                defaultValue: new Guid("00000000-0000-0000-0000-000000000000"));

            migrationBuilder.CreateIndex(
                name: "IX_PrintJobs_CompanyId",
                table: "PrintJobs",
                column: "CompanyId");

            // Backfill: every pre-existing job belongs to this install, and an
            // install has exactly ONE company (SetupService enforces it), so
            // reassign them all to it. The COUNT(*)=1 guard keeps this honest
            // if it ever runs against a multi-company database — guessing an
            // owner there would misroute slips, so those rows are left alone
            // (and flagged) instead of being assigned arbitrarily.
            migrationBuilder.Sql(@"
UPDATE pj
SET pj.CompanyId = c.Id
FROM PrintJobs pj
CROSS JOIN (SELECT TOP 1 Id FROM Core.Companies) c
WHERE pj.CompanyId = '00000000-0000-0000-0000-000000000000'
  AND (SELECT COUNT(*) FROM Core.Companies) = 1;");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_PrintJobs_CompanyId",
                table: "PrintJobs");

            migrationBuilder.DropColumn(
                name: "CompanyId",
                table: "PrintJobs");
        }
    }
}
