using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace MasterPOS.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class RelaxPayrollRunPeriodUniqueness : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_PayrollRuns_BranchId_PeriodYear_PeriodMonth_RunType",
                schema: "Workforce",
                table: "PayrollRuns");

            migrationBuilder.CreateIndex(
                name: "IX_PayrollRuns_BranchId_PeriodYear_PeriodMonth_RunType",
                schema: "Workforce",
                table: "PayrollRuns",
                columns: new[] { "BranchId", "PeriodYear", "PeriodMonth", "RunType" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_PayrollRuns_BranchId_PeriodYear_PeriodMonth_RunType",
                schema: "Workforce",
                table: "PayrollRuns");

            migrationBuilder.CreateIndex(
                name: "IX_PayrollRuns_BranchId_PeriodYear_PeriodMonth_RunType",
                schema: "Workforce",
                table: "PayrollRuns",
                columns: new[] { "BranchId", "PeriodYear", "PeriodMonth", "RunType" },
                unique: true);
        }
    }
}
