using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace MasterPOS.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class AddOfferScopingAndHours : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<bool>(
                name: "ApplyToAllProducts",
                schema: "Masters",
                table: "DiscountOffers",
                type: "bit",
                nullable: false,
                defaultValue: true);

            migrationBuilder.AddColumn<TimeOnly>(
                name: "DailyEndTime",
                schema: "Masters",
                table: "DiscountOffers",
                type: "time",
                nullable: true);

            migrationBuilder.AddColumn<TimeOnly>(
                name: "DailyStartTime",
                schema: "Masters",
                table: "DiscountOffers",
                type: "time",
                nullable: true);

            migrationBuilder.CreateTable(
                name: "OfferProductGroups",
                schema: "Masters",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false, defaultValueSql: "NEWSEQUENTIALID()"),
                    OfferId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    ProductGroupId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    CreatedAtUtc = table.Column<DateTime>(type: "datetime2(3)", nullable: false, defaultValueSql: "SYSUTCDATETIME()"),
                    CreatedByUserId = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    ModifiedAtUtc = table.Column<DateTime>(type: "datetime2(3)", nullable: true),
                    ModifiedByUserId = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    IsDeleted = table.Column<bool>(type: "bit", nullable: false, defaultValue: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_OfferProductGroups", x => x.Id);
                    table.ForeignKey(
                        name: "FK_OfferProductGroups_DiscountOffers_OfferId",
                        column: x => x.OfferId,
                        principalSchema: "Masters",
                        principalTable: "DiscountOffers",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_OfferProductGroups_ProductGroups_ProductGroupId",
                        column: x => x.ProductGroupId,
                        principalSchema: "Masters",
                        principalTable: "ProductGroups",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "OfferProducts",
                schema: "Masters",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false, defaultValueSql: "NEWSEQUENTIALID()"),
                    OfferId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    ProductId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    CreatedAtUtc = table.Column<DateTime>(type: "datetime2(3)", nullable: false, defaultValueSql: "SYSUTCDATETIME()"),
                    CreatedByUserId = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    ModifiedAtUtc = table.Column<DateTime>(type: "datetime2(3)", nullable: true),
                    ModifiedByUserId = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    IsDeleted = table.Column<bool>(type: "bit", nullable: false, defaultValue: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_OfferProducts", x => x.Id);
                    table.ForeignKey(
                        name: "FK_OfferProducts_DiscountOffers_OfferId",
                        column: x => x.OfferId,
                        principalSchema: "Masters",
                        principalTable: "DiscountOffers",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_OfferProducts_Products_ProductId",
                        column: x => x.ProductId,
                        principalSchema: "Masters",
                        principalTable: "Products",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_OfferProductGroups_OfferId_ProductGroupId",
                schema: "Masters",
                table: "OfferProductGroups",
                columns: new[] { "OfferId", "ProductGroupId" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_OfferProductGroups_ProductGroupId",
                schema: "Masters",
                table: "OfferProductGroups",
                column: "ProductGroupId");

            migrationBuilder.CreateIndex(
                name: "IX_OfferProducts_OfferId_ProductId",
                schema: "Masters",
                table: "OfferProducts",
                columns: new[] { "OfferId", "ProductId" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_OfferProducts_ProductId",
                schema: "Masters",
                table: "OfferProducts",
                column: "ProductId");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "OfferProductGroups",
                schema: "Masters");

            migrationBuilder.DropTable(
                name: "OfferProducts",
                schema: "Masters");

            migrationBuilder.DropColumn(
                name: "ApplyToAllProducts",
                schema: "Masters",
                table: "DiscountOffers");

            migrationBuilder.DropColumn(
                name: "DailyEndTime",
                schema: "Masters",
                table: "DiscountOffers");

            migrationBuilder.DropColumn(
                name: "DailyStartTime",
                schema: "Masters",
                table: "DiscountOffers");
        }
    }
}
