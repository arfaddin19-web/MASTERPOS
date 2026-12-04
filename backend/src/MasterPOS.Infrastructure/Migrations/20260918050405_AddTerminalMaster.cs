using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace MasterPOS.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class AddTerminalMaster : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "Terminals",
                schema: "Masters",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false, defaultValueSql: "NEWSEQUENTIALID()"),
                    BranchId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    Name = table.Column<string>(type: "nvarchar(50)", maxLength: 50, nullable: false),
                    IsActive = table.Column<bool>(type: "bit", nullable: false, defaultValue: true),
                    CreatedAtUtc = table.Column<DateTime>(type: "datetime2(3)", nullable: false, defaultValueSql: "SYSUTCDATETIME()"),
                    CreatedByUserId = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    ModifiedAtUtc = table.Column<DateTime>(type: "datetime2(3)", nullable: true),
                    ModifiedByUserId = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    IsDeleted = table.Column<bool>(type: "bit", nullable: false, defaultValue: false),
                    CompanyId = table.Column<Guid>(type: "uniqueidentifier", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Terminals", x => x.Id);
                    table.ForeignKey(
                        name: "FK_Terminals_Branches_BranchId",
                        column: x => x.BranchId,
                        principalSchema: "Core",
                        principalTable: "Branches",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_Terminals_Companies_CompanyId",
                        column: x => x.CompanyId,
                        principalSchema: "Core",
                        principalTable: "Companies",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_Terminals_BranchId_Name",
                schema: "Masters",
                table: "Terminals",
                columns: new[] { "BranchId", "Name" },
                unique: true,
                filter: "[IsDeleted] = 0");

            migrationBuilder.CreateIndex(
                name: "IX_Terminals_CompanyId",
                schema: "Masters",
                table: "Terminals",
                column: "CompanyId");

            migrationBuilder.Sql(@"
INSERT INTO [Masters].[Terminals]
    ([Id], [CompanyId], [BranchId], [Name], [IsActive], [CreatedAtUtc], [IsDeleted])
SELECT NEWID(), src.CompanyId, src.BranchId, src.Name, 1, SYSUTCDATETIME(), 0
FROM (
    SELECT CompanyId, BranchId, COALESCE(NULLIF(LTRIM(RTRIM(TerminalName)), N''), N'Default') AS Name
    FROM [Sales].[Orders] WHERE LTRIM(RTRIM(COALESCE(TerminalName, N''))) <> N''
    UNION
    SELECT CompanyId, BranchId, COALESCE(NULLIF(LTRIM(RTRIM(TerminalName)), N''), N'Default') AS Name
    FROM [Sales].[CashPayouts] WHERE LTRIM(RTRIM(COALESCE(TerminalName, N''))) <> N''
    UNION
    SELECT CompanyId, BranchId, COALESCE(NULLIF(LTRIM(RTRIM(TerminalName)), N''), N'Default') AS Name
    FROM [Sales].[SalesReturns] WHERE LTRIM(RTRIM(COALESCE(TerminalName, N''))) <> N''
    UNION
    SELECT CompanyId, BranchId, LTRIM(RTRIM(TerminalName)) AS Name
    FROM [Sales].[PosSessions] WHERE LTRIM(RTRIM(TerminalName)) <> N''
) src
GROUP BY src.CompanyId, src.BranchId, src.Name;");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "Terminals",
                schema: "Masters");
        }
    }
}
