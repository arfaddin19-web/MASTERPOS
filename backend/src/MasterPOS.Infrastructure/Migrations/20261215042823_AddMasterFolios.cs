using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace MasterPOS.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class AddMasterFolios : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<Guid>(
                name: "MasterFolioId",
                schema: "Hotel",
                table: "Folios",
                type: "uniqueidentifier",
                nullable: true);

            migrationBuilder.CreateTable(
                name: "MasterFolios",
                schema: "Hotel",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false, defaultValueSql: "NEWSEQUENTIALID()"),
                    Name = table.Column<string>(type: "nvarchar(150)", maxLength: 150, nullable: false),
                    CustomerName = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: true),
                    Phone = table.Column<string>(type: "nvarchar(20)", maxLength: 20, nullable: true),
                    Notes = table.Column<string>(type: "nvarchar(500)", maxLength: 500, nullable: true),
                    CreatedAtUtc = table.Column<DateTime>(type: "datetime2(3)", nullable: false, defaultValueSql: "SYSUTCDATETIME()"),
                    CreatedByUserId = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    ModifiedAtUtc = table.Column<DateTime>(type: "datetime2(3)", nullable: true),
                    ModifiedByUserId = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    IsDeleted = table.Column<bool>(type: "bit", nullable: false, defaultValue: false),
                    CompanyId = table.Column<Guid>(type: "uniqueidentifier", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_MasterFolios", x => x.Id);
                    table.ForeignKey(
                        name: "FK_MasterFolios_Companies_CompanyId",
                        column: x => x.CompanyId,
                        principalSchema: "Core",
                        principalTable: "Companies",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_Folios_MasterFolioId",
                schema: "Hotel",
                table: "Folios",
                column: "MasterFolioId");

            migrationBuilder.CreateIndex(
                name: "IX_MasterFolios_CompanyId_Name",
                schema: "Hotel",
                table: "MasterFolios",
                columns: new[] { "CompanyId", "Name" },
                unique: true,
                filter: "[IsDeleted] = 0");

            migrationBuilder.AddForeignKey(
                name: "FK_Folios_MasterFolios_MasterFolioId",
                schema: "Hotel",
                table: "Folios",
                column: "MasterFolioId",
                principalSchema: "Hotel",
                principalTable: "MasterFolios",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_Folios_MasterFolios_MasterFolioId",
                schema: "Hotel",
                table: "Folios");

            migrationBuilder.DropTable(
                name: "MasterFolios",
                schema: "Hotel");

            migrationBuilder.DropIndex(
                name: "IX_Folios_MasterFolioId",
                schema: "Hotel",
                table: "Folios");

            migrationBuilder.DropColumn(
                name: "MasterFolioId",
                schema: "Hotel",
                table: "Folios");
        }
    }
}
