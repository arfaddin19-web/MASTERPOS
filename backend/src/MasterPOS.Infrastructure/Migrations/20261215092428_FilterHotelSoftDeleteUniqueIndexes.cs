using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace MasterPOS.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class FilterHotelSoftDeleteUniqueIndexes : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_ExchangeRates_CompanyId_CurrencyId_RateDate",
                schema: "Hotel",
                table: "ExchangeRates");

            migrationBuilder.DropIndex(
                name: "IX_Currencies_CompanyId_Code",
                schema: "Hotel",
                table: "Currencies");

            migrationBuilder.CreateIndex(
                name: "IX_ExchangeRates_CompanyId_CurrencyId_RateDate",
                schema: "Hotel",
                table: "ExchangeRates",
                columns: new[] { "CompanyId", "CurrencyId", "RateDate" },
                unique: true,
                filter: "[IsDeleted] = 0");

            migrationBuilder.CreateIndex(
                name: "IX_Currencies_CompanyId_Code",
                schema: "Hotel",
                table: "Currencies",
                columns: new[] { "CompanyId", "Code" },
                unique: true,
                filter: "[IsDeleted] = 0");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_ExchangeRates_CompanyId_CurrencyId_RateDate",
                schema: "Hotel",
                table: "ExchangeRates");

            migrationBuilder.DropIndex(
                name: "IX_Currencies_CompanyId_Code",
                schema: "Hotel",
                table: "Currencies");

            migrationBuilder.CreateIndex(
                name: "IX_ExchangeRates_CompanyId_CurrencyId_RateDate",
                schema: "Hotel",
                table: "ExchangeRates",
                columns: new[] { "CompanyId", "CurrencyId", "RateDate" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_Currencies_CompanyId_Code",
                schema: "Hotel",
                table: "Currencies",
                columns: new[] { "CompanyId", "Code" },
                unique: true);
        }
    }
}
