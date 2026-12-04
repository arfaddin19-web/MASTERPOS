using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace MasterPOS.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class AddWebOrdering : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.EnsureSchema(
                name: "Web");

            migrationBuilder.AddColumn<bool>(
                name: "IsOnlineVisible",
                schema: "Masters",
                table: "Products",
                type: "bit",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<string>(
                name: "OnlineDescription",
                schema: "Masters",
                table: "Products",
                type: "nvarchar(max)",
                nullable: true);

            migrationBuilder.CreateTable(
                name: "Customers",
                schema: "Web",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false, defaultValueSql: "NEWSEQUENTIALID()"),
                    PartyId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    Email = table.Column<string>(type: "nvarchar(254)", maxLength: 254, nullable: false),
                    PasswordHash = table.Column<string>(type: "nvarchar(500)", maxLength: 500, nullable: false),
                    Phone = table.Column<string>(type: "nvarchar(30)", maxLength: 30, nullable: true),
                    IsActive = table.Column<bool>(type: "bit", nullable: false, defaultValue: true),
                    Name = table.Column<string>(type: "nvarchar(120)", maxLength: 120, nullable: false),
                    LastLoginAtUtc = table.Column<DateTime>(type: "datetime2", nullable: true),
                    CreatedAtUtc = table.Column<DateTime>(type: "datetime2(3)", nullable: false, defaultValueSql: "SYSUTCDATETIME()"),
                    CreatedByUserId = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    ModifiedAtUtc = table.Column<DateTime>(type: "datetime2(3)", nullable: true),
                    ModifiedByUserId = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    IsDeleted = table.Column<bool>(type: "bit", nullable: false, defaultValue: false),
                    CompanyId = table.Column<Guid>(type: "uniqueidentifier", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Customers", x => x.Id);
                    table.ForeignKey(
                        name: "FK_Customers_Companies_CompanyId",
                        column: x => x.CompanyId,
                        principalSchema: "Core",
                        principalTable: "Companies",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_Customers_Parties_PartyId",
                        column: x => x.PartyId,
                        principalSchema: "Masters",
                        principalTable: "Parties",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "DeliveryZones",
                schema: "Web",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false, defaultValueSql: "NEWSEQUENTIALID()"),
                    Name = table.Column<string>(type: "nvarchar(120)", maxLength: 120, nullable: false),
                    Area = table.Column<string>(type: "nvarchar(300)", maxLength: 300, nullable: true),
                    Fee = table.Column<decimal>(type: "decimal(18,2)", precision: 18, scale: 2, nullable: false),
                    MinOrder = table.Column<decimal>(type: "decimal(18,2)", precision: 18, scale: 2, nullable: true),
                    IsActive = table.Column<bool>(type: "bit", nullable: false, defaultValue: true),
                    SortOrder = table.Column<int>(type: "int", nullable: false, defaultValue: 0),
                    CreatedAtUtc = table.Column<DateTime>(type: "datetime2(3)", nullable: false, defaultValueSql: "SYSUTCDATETIME()"),
                    CreatedByUserId = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    ModifiedAtUtc = table.Column<DateTime>(type: "datetime2(3)", nullable: true),
                    ModifiedByUserId = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    IsDeleted = table.Column<bool>(type: "bit", nullable: false, defaultValue: false),
                    CompanyId = table.Column<Guid>(type: "uniqueidentifier", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_DeliveryZones", x => x.Id);
                    table.CheckConstraint("CK_DeliveryZones_Fee", "[Fee] >= 0");
                    table.CheckConstraint("CK_DeliveryZones_MinOrder", "[MinOrder] IS NULL OR [MinOrder] >= 0");
                    table.CheckConstraint("CK_DeliveryZones_SortOrder", "[SortOrder] >= 0");
                    table.ForeignKey(
                        name: "FK_DeliveryZones_Companies_CompanyId",
                        column: x => x.CompanyId,
                        principalSchema: "Core",
                        principalTable: "Companies",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "Orders",
                schema: "Web",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false, defaultValueSql: "NEWSEQUENTIALID()"),
                    OrderId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    WebCustomerId = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    DeliveryZoneId = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    DeliveryAddress = table.Column<string>(type: "nvarchar(400)", maxLength: 400, nullable: false),
                    Phone = table.Column<string>(type: "nvarchar(30)", maxLength: 30, nullable: false),
                    TrackingCode = table.Column<string>(type: "nvarchar(40)", maxLength: 40, nullable: false),
                    FulfilmentStatus = table.Column<string>(type: "nvarchar(20)", maxLength: 20, nullable: false, defaultValue: "Received"),
                    PaymentStatus = table.Column<string>(type: "nvarchar(15)", maxLength: 15, nullable: false, defaultValue: "Pending"),
                    FonepayPrn = table.Column<string>(type: "nvarchar(80)", maxLength: 80, nullable: true),
                    CustomerNote = table.Column<string>(type: "nvarchar(500)", maxLength: 500, nullable: true),
                    FulfilmentNote = table.Column<string>(type: "nvarchar(300)", maxLength: 300, nullable: true),
                    PlacedAtUtc = table.Column<DateTime>(type: "datetime2(3)", nullable: false, defaultValueSql: "SYSUTCDATETIME()"),
                    StatusChangedAtUtc = table.Column<DateTime>(type: "datetime2(3)", nullable: true),
                    PaidAtUtc = table.Column<DateTime>(type: "datetime2(3)", nullable: true),
                    CreatedAtUtc = table.Column<DateTime>(type: "datetime2(3)", nullable: false, defaultValueSql: "SYSUTCDATETIME()"),
                    CreatedByUserId = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    ModifiedAtUtc = table.Column<DateTime>(type: "datetime2(3)", nullable: true),
                    ModifiedByUserId = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    IsDeleted = table.Column<bool>(type: "bit", nullable: false, defaultValue: false),
                    CompanyId = table.Column<Guid>(type: "uniqueidentifier", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Orders", x => x.Id);
                    table.CheckConstraint("CK_WebOrders_Address", "LEN(RTRIM([DeliveryAddress])) > 0");
                    table.CheckConstraint("CK_WebOrders_Fulfilment", "[FulfilmentStatus] IN (N'Received', N'Preparing', N'OutForDelivery', N'Delivered', N'Cancelled')");
                    table.CheckConstraint("CK_WebOrders_Payment", "[PaymentStatus] IN (N'Pending', N'Paid', N'Failed', N'Refunded')");
                    table.CheckConstraint("CK_WebOrders_Phone", "LEN(RTRIM([Phone])) > 0");
                    table.ForeignKey(
                        name: "FK_Orders_Companies_CompanyId",
                        column: x => x.CompanyId,
                        principalSchema: "Core",
                        principalTable: "Companies",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_Orders_Customers_WebCustomerId",
                        column: x => x.WebCustomerId,
                        principalSchema: "Web",
                        principalTable: "Customers",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_Orders_DeliveryZones_DeliveryZoneId",
                        column: x => x.DeliveryZoneId,
                        principalSchema: "Web",
                        principalTable: "DeliveryZones",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_Orders_Orders_OrderId",
                        column: x => x.OrderId,
                        principalSchema: "Sales",
                        principalTable: "Orders",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_Customers_CompanyId_Email",
                schema: "Web",
                table: "Customers",
                columns: new[] { "CompanyId", "Email" },
                unique: true,
                filter: "[IsDeleted] = 0");

            migrationBuilder.CreateIndex(
                name: "IX_Customers_CompanyId_PartyId",
                schema: "Web",
                table: "Customers",
                columns: new[] { "CompanyId", "PartyId" },
                unique: true,
                filter: "[IsDeleted] = 0");

            migrationBuilder.CreateIndex(
                name: "IX_Customers_PartyId",
                schema: "Web",
                table: "Customers",
                column: "PartyId");

            migrationBuilder.CreateIndex(
                name: "IX_DeliveryZones_CompanyId_IsActive_SortOrder",
                schema: "Web",
                table: "DeliveryZones",
                columns: new[] { "CompanyId", "IsActive", "SortOrder" },
                filter: "[IsDeleted] = 0");

            migrationBuilder.CreateIndex(
                name: "IX_DeliveryZones_CompanyId_Name",
                schema: "Web",
                table: "DeliveryZones",
                columns: new[] { "CompanyId", "Name" },
                unique: true,
                filter: "[IsDeleted] = 0");

            migrationBuilder.CreateIndex(
                name: "IX_Orders_CompanyId_FulfilmentStatus_PlacedAtUtc",
                schema: "Web",
                table: "Orders",
                columns: new[] { "CompanyId", "FulfilmentStatus", "PlacedAtUtc" },
                filter: "[IsDeleted] = 0");

            migrationBuilder.CreateIndex(
                name: "IX_Orders_CompanyId_OrderId",
                schema: "Web",
                table: "Orders",
                columns: new[] { "CompanyId", "OrderId" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_Orders_CompanyId_TrackingCode",
                schema: "Web",
                table: "Orders",
                columns: new[] { "CompanyId", "TrackingCode" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_Orders_CompanyId_WebCustomerId",
                schema: "Web",
                table: "Orders",
                columns: new[] { "CompanyId", "WebCustomerId" },
                filter: "[IsDeleted] = 0");

            migrationBuilder.CreateIndex(
                name: "IX_Orders_DeliveryZoneId",
                schema: "Web",
                table: "Orders",
                column: "DeliveryZoneId");

            migrationBuilder.CreateIndex(
                name: "IX_Orders_OrderId",
                schema: "Web",
                table: "Orders",
                column: "OrderId");

            migrationBuilder.CreateIndex(
                name: "IX_Orders_WebCustomerId",
                schema: "Web",
                table: "Orders",
                column: "WebCustomerId");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            // NOTE: EF's generated Down() here also emitted a DropForeignKey
            // for "FK_Orders_Companies_CompanyId" with schema "Sales" — a
            // naming collision: Sales.Orders and Web.Orders both produce a
            // constraint of that exact name, so the rollback targeted the MAIN
            // orders table and would have stripped its CompanyId (tenant) FK.
            // Removed deliberately. Each Web.Orders FK dies with its table when
            // DropTable runs below, and Up() never dropped a Sales constraint,
            // so this is now exactly symmetric with Up().
            migrationBuilder.DropTable(
                name: "Orders",
                schema: "Web");

            migrationBuilder.DropTable(
                name: "Customers",
                schema: "Web");

            migrationBuilder.DropTable(
                name: "DeliveryZones",
                schema: "Web");

            migrationBuilder.DropColumn(
                name: "IsOnlineVisible",
                schema: "Masters",
                table: "Products");

            migrationBuilder.DropColumn(
                name: "OnlineDescription",
                schema: "Masters",
                table: "Products");
        }
    }
}
