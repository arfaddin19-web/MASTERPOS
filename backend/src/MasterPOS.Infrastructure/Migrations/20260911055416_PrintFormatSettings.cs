using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace MasterPOS.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class PrintFormatSettings : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "ReceiptFooterText",
                schema: "Core",
                table: "Companies");

            migrationBuilder.DropColumn(
                name: "ReceiptFormat",
                schema: "Core",
                table: "Companies");

            migrationBuilder.DropColumn(
                name: "ReceiptShowAddress",
                schema: "Core",
                table: "Companies");

            migrationBuilder.DropColumn(
                name: "ReceiptShowPhone",
                schema: "Core",
                table: "Companies");

            migrationBuilder.DropColumn(
                name: "ReceiptShowVat",
                schema: "Core",
                table: "Companies");

            migrationBuilder.CreateTable(
                name: "PrintFormatSettings",
                schema: "Core",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false, defaultValueSql: "NEWSEQUENTIALID()"),
                    CompanyId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    DocumentType = table.Column<string>(type: "nvarchar(30)", maxLength: 30, nullable: false),
                    Format = table.Column<string>(type: "nvarchar(10)", maxLength: 10, nullable: false),
                    ShowPhone = table.Column<bool>(type: "bit", nullable: false, defaultValue: true),
                    ShowAddress = table.Column<bool>(type: "bit", nullable: false, defaultValue: true),
                    ShowVat = table.Column<bool>(type: "bit", nullable: false, defaultValue: true),
                    ShowPan = table.Column<bool>(type: "bit", nullable: false, defaultValue: true),
                    FooterText = table.Column<string>(type: "nvarchar(300)", maxLength: 300, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_PrintFormatSettings", x => x.Id);
                    table.ForeignKey(
                        name: "FK_PrintFormatSettings_Companies_CompanyId",
                        column: x => x.CompanyId,
                        principalSchema: "Core",
                        principalTable: "Companies",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_PrintFormatSettings_CompanyId",
                schema: "Core",
                table: "PrintFormatSettings",
                column: "CompanyId");

            // Seed a default print-format profile for every document type for
            // companies that exist today (brand-new setups get the same rows
            // from SetupService). Office vouchers default to A4; receipts and
            // KOTs to 80mm thermal.
            migrationBuilder.Sql("""
                INSERT INTO [Core].[PrintFormatSettings]
                    ([Id], [CompanyId], [DocumentType], [Format], [ShowPhone], [ShowAddress], [ShowVat], [ShowPan], [FooterText])
                SELECT NEWID(), c.[Id], dt.[DocumentType],
                       CASE WHEN dt.[DocumentType] IN (N'PurchaseInvoice', N'PurchaseReturn', N'StockTransfer', N'OpeningStock', N'Journal', N'Payment')
                            THEN N'A4' ELSE N'Thermal' END,
                       1, 1, 1, 1, NULL
                FROM [Core].[Companies] c
                CROSS APPLY (VALUES
                    (N'Receipt'), (N'Kot'), (N'PurchaseInvoice'), (N'PurchaseReturn'),
                    (N'StockTransfer'), (N'OpeningStock'), (N'Journal'), (N'Payment')) dt([DocumentType]);
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "PrintFormatSettings",
                schema: "Core");

            migrationBuilder.AddColumn<string>(
                name: "ReceiptFooterText",
                schema: "Core",
                table: "Companies",
                type: "nvarchar(max)",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "ReceiptFormat",
                schema: "Core",
                table: "Companies",
                type: "nvarchar(max)",
                nullable: false,
                defaultValue: "");

            migrationBuilder.AddColumn<bool>(
                name: "ReceiptShowAddress",
                schema: "Core",
                table: "Companies",
                type: "bit",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<bool>(
                name: "ReceiptShowPhone",
                schema: "Core",
                table: "Companies",
                type: "bit",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<bool>(
                name: "ReceiptShowVat",
                schema: "Core",
                table: "Companies",
                type: "bit",
                nullable: false,
                defaultValue: false);
        }
    }
}
