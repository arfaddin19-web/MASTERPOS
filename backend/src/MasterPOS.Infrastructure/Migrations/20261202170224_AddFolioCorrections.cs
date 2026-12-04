using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace MasterPOS.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class AddFolioCorrections : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropCheckConstraint(
                name: "CK_FolioPayments_Amount",
                schema: "Hotel",
                table: "FolioPayments");

            migrationBuilder.DropCheckConstraint(
                name: "CK_FolioCharges_Amount",
                schema: "Hotel",
                table: "FolioCharges");

            migrationBuilder.AddColumn<Guid>(
                name: "RefundOfPaymentId",
                schema: "Hotel",
                table: "FolioPayments",
                type: "uniqueidentifier",
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "SourceChargeId",
                schema: "Hotel",
                table: "FolioCharges",
                type: "uniqueidentifier",
                nullable: true);

            migrationBuilder.AddCheckConstraint(
                name: "CK_FolioPayments_Amount",
                schema: "Hotel",
                table: "FolioPayments",
                sql: "[Amount] <> 0");

            migrationBuilder.AddCheckConstraint(
                name: "CK_FolioCharges_Amount",
                schema: "Hotel",
                table: "FolioCharges",
                sql: "[Amount] <> 0");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropCheckConstraint(
                name: "CK_FolioPayments_Amount",
                schema: "Hotel",
                table: "FolioPayments");

            migrationBuilder.DropCheckConstraint(
                name: "CK_FolioCharges_Amount",
                schema: "Hotel",
                table: "FolioCharges");

            migrationBuilder.DropColumn(
                name: "RefundOfPaymentId",
                schema: "Hotel",
                table: "FolioPayments");

            migrationBuilder.DropColumn(
                name: "SourceChargeId",
                schema: "Hotel",
                table: "FolioCharges");

            migrationBuilder.AddCheckConstraint(
                name: "CK_FolioPayments_Amount",
                schema: "Hotel",
                table: "FolioPayments",
                sql: "[Amount] > 0");

            migrationBuilder.AddCheckConstraint(
                name: "CK_FolioCharges_Amount",
                schema: "Hotel",
                table: "FolioCharges",
                sql: "[Amount] >= 0");
        }
    }
}
