using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace MasterPOS.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class AddHotelFolio : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<decimal>(
                name: "NightlyRate",
                schema: "Hotel",
                table: "RoomStays",
                type: "decimal(18,4)",
                precision: 18,
                scale: 4,
                nullable: false,
                defaultValue: 0m);

            migrationBuilder.CreateTable(
                name: "Folios",
                schema: "Hotel",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false, defaultValueSql: "NEWSEQUENTIALID()"),
                    BranchId = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    RoomStayId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    GuestId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    GuestName = table.Column<string>(type: "nvarchar(150)", maxLength: 150, nullable: false),
                    RoomNumber = table.Column<string>(type: "nvarchar(20)", maxLength: 20, nullable: false),
                    Status = table.Column<string>(type: "nvarchar(15)", maxLength: 15, nullable: false),
                    AdvanceAmount = table.Column<decimal>(type: "decimal(18,2)", precision: 18, scale: 2, nullable: false, defaultValue: 0m),
                    OpenedAtUtc = table.Column<DateTime>(type: "datetime2(3)", nullable: false),
                    SettledAtUtc = table.Column<DateTime>(type: "datetime2(3)", nullable: true),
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
                    table.PrimaryKey("PK_Folios", x => x.Id);
                    table.CheckConstraint("CK_Folios_Advance", "[AdvanceAmount] >= 0");
                    table.CheckConstraint("CK_Folios_Status", "[Status] IN (N'Open', N'Settled', N'Void')");
                    table.ForeignKey(
                        name: "FK_Folios_Branches_BranchId",
                        column: x => x.BranchId,
                        principalSchema: "Core",
                        principalTable: "Branches",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_Folios_Companies_CompanyId",
                        column: x => x.CompanyId,
                        principalSchema: "Core",
                        principalTable: "Companies",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_Folios_Guests_GuestId",
                        column: x => x.GuestId,
                        principalSchema: "Hotel",
                        principalTable: "Guests",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_Folios_RoomStays_RoomStayId",
                        column: x => x.RoomStayId,
                        principalSchema: "Hotel",
                        principalTable: "RoomStays",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "FolioCharges",
                schema: "Hotel",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false, defaultValueSql: "NEWSEQUENTIALID()"),
                    FolioId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    ChargeType = table.Column<string>(type: "nvarchar(15)", maxLength: 15, nullable: false),
                    Description = table.Column<string>(type: "nvarchar(250)", maxLength: 250, nullable: false),
                    Quantity = table.Column<decimal>(type: "decimal(18,3)", precision: 18, scale: 3, nullable: false, defaultValue: 1m),
                    UnitPrice = table.Column<decimal>(type: "decimal(18,4)", precision: 18, scale: 4, nullable: false),
                    Amount = table.Column<decimal>(type: "decimal(18,2)", precision: 18, scale: 2, nullable: false),
                    BusinessDate = table.Column<DateOnly>(type: "date", nullable: true),
                    SourceOrderId = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    PostedAtUtc = table.Column<DateTime>(type: "datetime2(3)", nullable: false),
                    CreatedAtUtc = table.Column<DateTime>(type: "datetime2(3)", nullable: false, defaultValueSql: "SYSUTCDATETIME()"),
                    CreatedByUserId = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    ModifiedAtUtc = table.Column<DateTime>(type: "datetime2(3)", nullable: true),
                    ModifiedByUserId = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    IsDeleted = table.Column<bool>(type: "bit", nullable: false, defaultValue: false),
                    CompanyId = table.Column<Guid>(type: "uniqueidentifier", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_FolioCharges", x => x.Id);
                    table.CheckConstraint("CK_FolioCharges_Amount", "[Amount] >= 0");
                    table.CheckConstraint("CK_FolioCharges_Quantity", "[Quantity] > 0");
                    table.CheckConstraint("CK_FolioCharges_Type", "[ChargeType] IN (N'Room', N'Restaurant', N'Laundry', N'Service', N'Other')");
                    table.ForeignKey(
                        name: "FK_FolioCharges_Companies_CompanyId",
                        column: x => x.CompanyId,
                        principalSchema: "Core",
                        principalTable: "Companies",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_FolioCharges_Folios_FolioId",
                        column: x => x.FolioId,
                        principalSchema: "Hotel",
                        principalTable: "Folios",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "FolioPayments",
                schema: "Hotel",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false, defaultValueSql: "NEWSEQUENTIALID()"),
                    FolioId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    PaymentMode = table.Column<string>(type: "nvarchar(15)", maxLength: 15, nullable: false),
                    Amount = table.Column<decimal>(type: "decimal(18,2)", precision: 18, scale: 2, nullable: false),
                    Reference = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: true),
                    ReceivedAtUtc = table.Column<DateTime>(type: "datetime2(3)", nullable: false),
                    Notes = table.Column<string>(type: "nvarchar(250)", maxLength: 250, nullable: true),
                    CreatedAtUtc = table.Column<DateTime>(type: "datetime2(3)", nullable: false, defaultValueSql: "SYSUTCDATETIME()"),
                    CreatedByUserId = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    ModifiedAtUtc = table.Column<DateTime>(type: "datetime2(3)", nullable: true),
                    ModifiedByUserId = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    IsDeleted = table.Column<bool>(type: "bit", nullable: false, defaultValue: false),
                    CompanyId = table.Column<Guid>(type: "uniqueidentifier", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_FolioPayments", x => x.Id);
                    table.CheckConstraint("CK_FolioPayments_Amount", "[Amount] > 0");
                    table.CheckConstraint("CK_FolioPayments_Mode", "[PaymentMode] IN (N'Cash', N'Card', N'Qr', N'Company', N'Bank', N'Other')");
                    table.ForeignKey(
                        name: "FK_FolioPayments_Companies_CompanyId",
                        column: x => x.CompanyId,
                        principalSchema: "Core",
                        principalTable: "Companies",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_FolioPayments_Folios_FolioId",
                        column: x => x.FolioId,
                        principalSchema: "Hotel",
                        principalTable: "Folios",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "IX_FolioCharges_CompanyId",
                schema: "Hotel",
                table: "FolioCharges",
                column: "CompanyId");

            migrationBuilder.CreateIndex(
                name: "IX_FolioCharges_FolioId",
                schema: "Hotel",
                table: "FolioCharges",
                column: "FolioId");

            migrationBuilder.CreateIndex(
                name: "IX_FolioCharges_FolioId_ChargeType_BusinessDate",
                schema: "Hotel",
                table: "FolioCharges",
                columns: new[] { "FolioId", "ChargeType", "BusinessDate" });

            migrationBuilder.CreateIndex(
                name: "IX_FolioPayments_CompanyId",
                schema: "Hotel",
                table: "FolioPayments",
                column: "CompanyId");

            migrationBuilder.CreateIndex(
                name: "IX_FolioPayments_FolioId",
                schema: "Hotel",
                table: "FolioPayments",
                column: "FolioId");

            migrationBuilder.CreateIndex(
                name: "IX_Folios_BranchId",
                schema: "Hotel",
                table: "Folios",
                column: "BranchId");

            migrationBuilder.CreateIndex(
                name: "IX_Folios_CompanyId_RoomStayId",
                schema: "Hotel",
                table: "Folios",
                columns: new[] { "CompanyId", "RoomStayId" },
                unique: true,
                filter: "[IsDeleted] = 0");

            migrationBuilder.CreateIndex(
                name: "IX_Folios_CompanyId_Status",
                schema: "Hotel",
                table: "Folios",
                columns: new[] { "CompanyId", "Status" },
                filter: "[IsDeleted] = 0");

            migrationBuilder.CreateIndex(
                name: "IX_Folios_GuestId",
                schema: "Hotel",
                table: "Folios",
                column: "GuestId");

            migrationBuilder.CreateIndex(
                name: "IX_Folios_RoomStayId",
                schema: "Hotel",
                table: "Folios",
                column: "RoomStayId");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "FolioCharges",
                schema: "Hotel");

            migrationBuilder.DropTable(
                name: "FolioPayments",
                schema: "Hotel");

            migrationBuilder.DropTable(
                name: "Folios",
                schema: "Hotel");

            migrationBuilder.DropColumn(
                name: "NightlyRate",
                schema: "Hotel",
                table: "RoomStays");
        }
    }
}
