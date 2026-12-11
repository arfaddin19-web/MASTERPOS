using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace MasterPOS.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class AddWebCheckout : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "PaymentMethod",
                schema: "Web",
                table: "Orders",
                type: "nvarchar(20)",
                maxLength: 20,
                nullable: true,
                defaultValue: "Cash");

            migrationBuilder.AddColumn<decimal>(
                name: "DeliveryFee",
                schema: "Web",
                table: "Orders",
                type: "decimal(18,2)",
                precision: 18,
                scale: 2,
                nullable: true,
                defaultValue: 0m);

            migrationBuilder.CreateTable(
                name: "PaymentAttempts",
                schema: "Web",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false, defaultValueSql: "NEWSEQUENTIALID()"),
                    WebOrderId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    Method = table.Column<string>(type: "nvarchar(20)", maxLength: 20, nullable: false),
                    Reference = table.Column<string>(type: "nvarchar(80)", maxLength: 80, nullable: false),
                    CorrelationId = table.Column<string>(type: "nvarchar(80)", maxLength: 80, nullable: true),
                    QrPayload = table.Column<string>(type: "nvarchar(2000)", maxLength: 2000, nullable: true),
                    Amount = table.Column<decimal>(type: "decimal(18,2)", precision: 18, scale: 2, nullable: false),
                    Status = table.Column<string>(type: "nvarchar(20)", maxLength: 20, nullable: false, defaultValue: "Initiated"),
                    CreatedAtUtc = table.Column<DateTime>(type: "datetime2(3)", nullable: false, defaultValueSql: "SYSUTCDATETIME()"),
                    PaidAtUtc = table.Column<DateTime>(type: "datetime2(3)", nullable: true),
                    LastDetail = table.Column<string>(type: "nvarchar(300)", maxLength: 300, nullable: true),
                    CreatedByUserId = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    ModifiedAtUtc = table.Column<DateTime>(type: "datetime2(3)", nullable: true),
                    ModifiedByUserId = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    IsDeleted = table.Column<bool>(type: "bit", nullable: false, defaultValue: false),
                    CompanyId = table.Column<Guid>(type: "uniqueidentifier", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_PaymentAttempts", x => x.Id);
                    table.CheckConstraint("CK_PaymentAttempts_Amount", "[Amount] > 0");
                    table.CheckConstraint("CK_PaymentAttempts_Method", "[Method] IN (N'Cash', N'Fonepay', N'ESewa')");
                    table.CheckConstraint("CK_PaymentAttempts_Status", "[Status] IN (N'Initiated', N'Paid', N'Failed')");
                    table.ForeignKey(
                        name: "FK_PaymentAttempts_Companies_CompanyId",
                        column: x => x.CompanyId,
                        principalSchema: "Core",
                        principalTable: "Companies",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_PaymentAttempts_Orders_WebOrderId",
                        column: x => x.WebOrderId,
                        principalSchema: "Web",
                        principalTable: "Orders",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_PaymentAttempts_CompanyId_Method_Reference",
                schema: "Web",
                table: "PaymentAttempts",
                columns: new[] { "CompanyId", "Method", "Reference" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_PaymentAttempts_CompanyId_Status_CreatedAtUtc",
                schema: "Web",
                table: "PaymentAttempts",
                columns: new[] { "CompanyId", "Status", "CreatedAtUtc" },
                filter: "[IsDeleted] = 0");

            migrationBuilder.CreateIndex(
                name: "IX_PaymentAttempts_CompanyId_WebOrderId",
                schema: "Web",
                table: "PaymentAttempts",
                columns: new[] { "CompanyId", "WebOrderId" });

            migrationBuilder.CreateIndex(
                name: "IX_PaymentAttempts_WebOrderId",
                schema: "Web",
                table: "PaymentAttempts",
                column: "WebOrderId");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "PaymentAttempts",
                schema: "Web");

            migrationBuilder.DropColumn(
                name: "PaymentMethod",
                schema: "Web",
                table: "Orders");

            migrationBuilder.DropColumn(
                name: "DeliveryFee",
                schema: "Web",
                table: "Orders");
        }
    }
}
