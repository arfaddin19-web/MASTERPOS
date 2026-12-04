using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace MasterPOS.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class AddEmployeeAdvancePaymentModesAndRecoveries : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "PaymentMode",
                schema: "Workforce",
                table: "EmployeeAdvances",
                type: "nvarchar(30)",
                maxLength: 30,
                nullable: true);

            migrationBuilder.CreateTable(
                name: "EmployeeAdvanceRecoveries",
                schema: "Workforce",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false, defaultValueSql: "NEWSEQUENTIALID()"),
                    AdvanceId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    Amount = table.Column<decimal>(type: "decimal(18,2)", precision: 18, scale: 2, nullable: false),
                    RecoveryDate = table.Column<DateOnly>(type: "date", nullable: false),
                    PaymentMode = table.Column<string>(type: "nvarchar(30)", maxLength: 30, nullable: true),
                    CreatedAtUtc = table.Column<DateTime>(type: "datetime2(3)", nullable: false, defaultValueSql: "SYSUTCDATETIME()"),
                    CreatedByUserId = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    ModifiedAtUtc = table.Column<DateTime>(type: "datetime2(3)", nullable: true),
                    ModifiedByUserId = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    IsDeleted = table.Column<bool>(type: "bit", nullable: false, defaultValue: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_EmployeeAdvanceRecoveries", x => x.Id);
                    table.CheckConstraint("CK_EmployeeAdvanceRecoveries_Amount", "[Amount] > 0");
                    table.ForeignKey(
                        name: "FK_EmployeeAdvanceRecoveries_EmployeeAdvances_AdvanceId",
                        column: x => x.AdvanceId,
                        principalSchema: "Workforce",
                        principalTable: "EmployeeAdvances",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_EmployeeAdvanceRecoveries_AdvanceId",
                schema: "Workforce",
                table: "EmployeeAdvanceRecoveries",
                column: "AdvanceId");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_EmployeeAdvanceRecoveries_AdvanceId",
                schema: "Workforce",
                table: "EmployeeAdvanceRecoveries");

            migrationBuilder.DropTable(
                name: "EmployeeAdvanceRecoveries",
                schema: "Workforce");

            migrationBuilder.DropColumn(
                name: "PaymentMode",
                schema: "Workforce",
                table: "EmployeeAdvances");
        }
    }
}