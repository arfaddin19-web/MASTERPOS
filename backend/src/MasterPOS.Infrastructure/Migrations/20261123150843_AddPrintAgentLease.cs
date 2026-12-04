using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace MasterPOS.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class AddPrintAgentLease : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.EnsureSchema(
                name: "Print");

            migrationBuilder.AddColumn<Guid>(
                name: "BranchId",
                table: "PrintJobs",
                type: "uniqueidentifier",
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "LeasedBy",
                table: "PrintJobs",
                type: "uniqueidentifier",
                nullable: true);

            migrationBuilder.AddColumn<DateTime>(
                name: "LeasedUntilUtc",
                table: "PrintJobs",
                type: "datetime2(3)",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "AgentVersion",
                schema: "Masters",
                table: "DeviceBindings",
                type: "nvarchar(20)",
                maxLength: 20,
                nullable: true);

            migrationBuilder.AddColumn<DateTime>(
                name: "LastSeenUtc",
                schema: "Masters",
                table: "DeviceBindings",
                type: "datetime2(3)",
                nullable: true);

            migrationBuilder.CreateTable(
                name: "PrintAgentEnrollments",
                schema: "Print",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false, defaultValueSql: "NEWSEQUENTIALID()"),
                    CompanyId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    BranchId = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    Name = table.Column<string>(type: "nvarchar(50)", maxLength: 50, nullable: false),
                    CodeHash = table.Column<string>(type: "nvarchar(64)", maxLength: 64, nullable: false),
                    CreatedAtUtc = table.Column<DateTime>(type: "datetime2(3)", nullable: false, defaultValueSql: "SYSUTCDATETIME()"),
                    ExpiresAtUtc = table.Column<DateTime>(type: "datetime2(3)", nullable: false),
                    ConsumedAtUtc = table.Column<DateTime>(type: "datetime2(3)", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_PrintAgentEnrollments", x => x.Id);
                });

            migrationBuilder.CreateIndex(
                name: "IX_PrintJobs_CompanyId_Status_CreatedAtUtc",
                table: "PrintJobs",
                columns: new[] { "CompanyId", "Status", "CreatedAtUtc" });

            migrationBuilder.CreateIndex(
                name: "IX_PrintAgentEnrollments_CodeHash",
                schema: "Print",
                table: "PrintAgentEnrollments",
                column: "CodeHash",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_PrintAgentEnrollments_CompanyId_CreatedAtUtc",
                schema: "Print",
                table: "PrintAgentEnrollments",
                columns: new[] { "CompanyId", "CreatedAtUtc" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "PrintAgentEnrollments",
                schema: "Print");

            migrationBuilder.DropIndex(
                name: "IX_PrintJobs_CompanyId_Status_CreatedAtUtc",
                table: "PrintJobs");

            migrationBuilder.DropColumn(
                name: "BranchId",
                table: "PrintJobs");

            migrationBuilder.DropColumn(
                name: "LeasedBy",
                table: "PrintJobs");

            migrationBuilder.DropColumn(
                name: "LeasedUntilUtc",
                table: "PrintJobs");

            migrationBuilder.DropColumn(
                name: "AgentVersion",
                schema: "Masters",
                table: "DeviceBindings");

            migrationBuilder.DropColumn(
                name: "LastSeenUtc",
                schema: "Masters",
                table: "DeviceBindings");
        }
    }
}
