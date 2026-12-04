using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace MasterPOS.Infrastructure.Migrations
{
    /// <inheritdoc />
    /// <summary>
    /// Page-level permissions: the RolePermissions matrix moves from one row
    /// per (Role, Module) to one row per (Role, Feature = page). Existing
    /// module rows are expanded to every page in that module's section using
    /// the old row's flags; new roles require the full 38-feature set
    /// (RoleService validates). CanPrint is seeded from CanView so existing
    /// roles keep their read/print behaviour, and every existing role gets an
    /// all-open RoleBillingPolicy so the register controls start backwards
    /// compatible for current users (new roles default strict).
    /// </summary>
    public partial class RolePermissionFeatureRedesign : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropCheckConstraint(
                name: "CK_RolePermissions_Module",
                schema: "Auth",
                table: "RolePermissions");

            migrationBuilder.AddColumn<string>(
                name: "Feature",
                schema: "Auth",
                table: "RolePermissions",
                type: "nvarchar(40)",
                maxLength: 40,
                nullable: true);

            migrationBuilder.AddColumn<bool>(
                name: "CanPrint",
                schema: "Auth",
                table: "RolePermissions",
                type: "bit",
                nullable: false,
                defaultValue: false);

            migrationBuilder.DropIndex(
                name: "IX_RolePermissions_RoleId_Module",
                schema: "Auth",
                table: "RolePermissions");

            migrationBuilder.CreateTable(
                name: "RoleBillingPolicies",
                schema: "Auth",
                columns: table => new
                {
                    RoleId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    MaxDiscountPct = table.Column<decimal>(type: "decimal(18,2)", precision: 18, scale: 2, nullable: true),
                    MaxDiscountAmount = table.Column<decimal>(type: "decimal(18,2)", precision: 18, scale: 2, nullable: true),
                    AllowCredit = table.Column<bool>(type: "bit", nullable: false, defaultValue: false),
                    CreditLimit = table.Column<decimal>(type: "decimal(18,2)", precision: 18, scale: 2, nullable: true),
                    AllowCancelSale = table.Column<bool>(type: "bit", nullable: false, defaultValue: false),
                    AllowStaffCredit = table.Column<bool>(type: "bit", nullable: false, defaultValue: false),
                    AllowFreeItem = table.Column<bool>(type: "bit", nullable: false, defaultValue: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_RoleBillingPolicies", x => x.RoleId);
                    table.ForeignKey(
                        name: "FK_RoleBillingPolicies_Roles_RoleId",
                        column: x => x.RoleId,
                        principalSchema: "Auth",
                        principalTable: "Roles",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            // Existing roles keep their register abilities — the admin can
            // tighten each role on the Users & Roles screen afterwards.
            migrationBuilder.Sql("""
                INSERT INTO [Auth].[RoleBillingPolicies]
                    ([RoleId], [AllowCancelSale], [AllowStaffCredit], [AllowFreeItem], [AllowCredit], [CreditLimit], [MaxDiscountPct], [MaxDiscountAmount])
                SELECT [Id], 1, 1, 1, 1, NULL, NULL, NULL FROM [Auth].[Roles]
                """);

            // Expand every (Role, Module) row to the full set of page features
            // in that module's section. CanPrint := CanView for backwards
            // compatibility with each role's existing read access.
            migrationBuilder.Sql("""
                INSERT INTO [Auth].[RolePermissions]
                    ([Id], [RoleId], [Module], [Feature], [CanView], [CanCreate], [CanEdit], [CanDelete], [CanPrint], [CanApprove])
                SELECT NEWID(), rp.[RoleId], m.[Module], m.[Feature], rp.[CanView], rp.[CanCreate], rp.[CanEdit], rp.[CanDelete], rp.[CanView], rp.[CanApprove]
                FROM [Auth].[RolePermissions] rp
                JOIN (VALUES
                    (N'Billing', N'Order'), (N'Billing', N'Billing'),
                    (N'Masters', N'Product'), (N'Masters', N'Unit'), (N'Masters', N'Category'),
                    (N'Masters', N'ProductGroup'), (N'Masters', N'Bom'), (N'Masters', N'Party'),
                    (N'Masters', N'Member'), (N'Masters', N'Table'), (N'Masters', N'Warehouse'),
                    (N'Masters', N'DiscountOffer'),
                    (N'Transactions', N'Purchase'), (N'Transactions', N'PurchaseReturn'),
                    (N'Transactions', N'StockTransfer'), (N'Transactions', N'StockAdjustment'),
                    (N'Transactions', N'OpeningStock'),
                    (N'Reports', N'Report'),
                    (N'Accounts', N'AccountLedger'), (N'Accounts', N'AccountSubLedger'),
                    (N'Accounts', N'AccountGroup'), (N'Accounts', N'JournalVoucher'),
                    (N'Accounts', N'PaymentVoucher'), (N'Accounts', N'ReceiptVoucher'),
                    (N'Accounts', N'BalanceConfirmation'), (N'Accounts', N'BankReconciliation'),
                    (N'Accounts', N'PartyReconciliation'),
                    (N'Workforce', N'Employee'), (N'Workforce', N'ShiftRoster'),
                    (N'Workforce', N'Attendance'), (N'Workforce', N'Leave'),
                    (N'Workforce', N'Advance'), (N'Workforce', N'SalaryStructure'),
                    (N'Workforce', N'Payroll'),
                    (N'Settings', N'User'), (N'Settings', N'Utility'), (N'Settings', N'BusinessSetting')
                ) m([Module], [Feature]) ON m.[Module] = rp.[Module]
                """);

            migrationBuilder.Sql("""
                DELETE FROM [Auth].[RolePermissions] WHERE [Feature] IS NULL
                """);

            migrationBuilder.CreateIndex(
                name: "IX_RolePermissions_RoleId_Feature",
                schema: "Auth",
                table: "RolePermissions",
                columns: new[] { "RoleId", "Feature" },
                unique: true);

            migrationBuilder.AlterColumn<string>(
                name: "Feature",
                schema: "Auth",
                table: "RolePermissions",
                type: "nvarchar(40)",
                maxLength: 40,
                nullable: false,
                defaultValue: "");

            migrationBuilder.DropColumn(
                name: "Module",
                schema: "Auth",
                table: "RolePermissions");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "Module",
                schema: "Auth",
                table: "RolePermissions",
                type: "nvarchar(40)",
                maxLength: 40,
                nullable: false,
                defaultValue: "");

            migrationBuilder.Sql("""
                UPDATE [Auth].[RolePermissions]
                SET [Module] = CASE [Feature]
                    WHEN N'Order' THEN N'Billing' WHEN N'Billing' THEN N'Billing'
                    WHEN N'Product' THEN N'Masters' WHEN N'Unit' THEN N'Masters'
                    WHEN N'Category' THEN N'Masters' WHEN N'ProductGroup' THEN N'Masters'
                    WHEN N'Bom' THEN N'Masters' WHEN N'Party' THEN N'Masters'
                    WHEN N'Member' THEN N'Masters' WHEN N'Table' THEN N'Masters'
                    WHEN N'Warehouse' THEN N'Masters' WHEN N'DiscountOffer' THEN N'Masters'
                    WHEN N'Purchase' THEN N'Transactions' WHEN N'PurchaseReturn' THEN N'Transactions'
                    WHEN N'StockTransfer' THEN N'Transactions' WHEN N'StockAdjustment' THEN N'Transactions'
                    WHEN N'OpeningStock' THEN N'Transactions' WHEN N'Report' THEN N'Reports'
                    WHEN N'AccountLedger' THEN N'Transactions' WHEN N'AccountSubLedger' THEN N'Transactions'
                    WHEN N'AccountGroup' THEN N'Transactions' WHEN N'JournalVoucher' THEN N'Transactions'
                    WHEN N'PaymentVoucher' THEN N'Transactions' WHEN N'ReceiptVoucher' THEN N'Transactions'
                    WHEN N'BalanceConfirmation' THEN N'Transactions' WHEN N'BankReconciliation' THEN N'Transactions'
                    WHEN N'PartyReconciliation' THEN N'Transactions'
                    WHEN N'Employee' THEN N'Workforce' WHEN N'ShiftRoster' THEN N'Workforce'
                    WHEN N'Attendance' THEN N'Workforce' WHEN N'Leave' THEN N'Workforce'
                    WHEN N'Advance' THEN N'Workforce' WHEN N'SalaryStructure' THEN N'Workforce'
                    WHEN N'Payroll' THEN N'Workforce'
                    WHEN N'User' THEN N'Settings' WHEN N'Utility' THEN N'Settings'
                    WHEN N'BusinessSetting' THEN N'Settings'
                END
                """);

            migrationBuilder.Sql("""
                DELETE FROM [Auth].[RolePermissions]
                WHERE [Feature] NOT IN (
                    N'Order', N'Billing', N'Product', N'Category', N'Bom', N'Party',
                    N'Member', N'Table', N'Warehouse', N'DiscountOffer', N'Purchase',
                    N'PurchaseReturn', N'StockTransfer', N'StockAdjustment', N'OpeningStock',
                    N'Report', N'JournalVoucher', N'PaymentVoucher', N'ReceiptVoucher',
                    N'BalanceConfirmation', N'BankReconciliation', N'PartyReconciliation',
                    N'Employee', N'ShiftRoster', N'Attendance', N'Leave', N'Advance',
                    N'SalaryStructure', N'Payroll', N'User', N'Utility', N'BusinessSetting')
                """);

            migrationBuilder.DropIndex(
                name: "IX_RolePermissions_RoleId_Feature",
                schema: "Auth",
                table: "RolePermissions");

            migrationBuilder.CreateIndex(
                name: "IX_RolePermissions_RoleId_Module",
                schema: "Auth",
                table: "RolePermissions",
                column: "Module");

            migrationBuilder.DropColumn(
                name: "CanPrint",
                schema: "Auth",
                table: "RolePermissions");

            migrationBuilder.DropColumn(
                name: "Feature",
                schema: "Auth",
                table: "RolePermissions");

            migrationBuilder.DropTable(
                name: "RoleBillingPolicies",
                schema: "Auth");

            migrationBuilder.AddCheckConstraint(
                name: "CK_RolePermissions_Module",
                schema: "Auth",
                table: "RolePermissions",
                sql: "[Module] IN (N'Billing', N'Masters', N'Inventory', N'Transactions', N'Reports', N'Workforce', N'Settings')");
        }
    }
}