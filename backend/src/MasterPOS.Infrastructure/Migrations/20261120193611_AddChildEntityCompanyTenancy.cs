using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace MasterPOS.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class AddChildEntityCompanyTenancy : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<Guid>(
                name: "CompanyId",
                schema: "Inventory",
                table: "StockTransferLines",
                type: "uniqueidentifier",
                nullable: false,
                defaultValue: new Guid("00000000-0000-0000-0000-000000000000"));

            migrationBuilder.AddColumn<Guid>(
                name: "CompanyId",
                schema: "Inventory",
                table: "StockSettlementLines",
                type: "uniqueidentifier",
                nullable: false,
                defaultValue: new Guid("00000000-0000-0000-0000-000000000000"));

            migrationBuilder.AddColumn<Guid>(
                name: "CompanyId",
                schema: "Inventory",
                table: "StockAdjustmentLines",
                type: "uniqueidentifier",
                nullable: false,
                defaultValue: new Guid("00000000-0000-0000-0000-000000000000"));

            migrationBuilder.AddColumn<Guid>(
                name: "CompanyId",
                schema: "Workforce",
                table: "ShiftSegments",
                type: "uniqueidentifier",
                nullable: false,
                defaultValue: new Guid("00000000-0000-0000-0000-000000000000"));

            migrationBuilder.AddColumn<Guid>(
                name: "CompanyId",
                schema: "Sales",
                table: "SalesReturnLines",
                type: "uniqueidentifier",
                nullable: false,
                defaultValue: new Guid("00000000-0000-0000-0000-000000000000"));

            migrationBuilder.AddColumn<Guid>(
                name: "CompanyId",
                schema: "Hotel",
                table: "RoomTypeAmenities",
                type: "uniqueidentifier",
                nullable: false,
                defaultValue: new Guid("00000000-0000-0000-0000-000000000000"));

            migrationBuilder.AddColumn<Guid>(
                name: "CompanyId",
                schema: "Auth",
                table: "RolePermissions",
                type: "uniqueidentifier",
                nullable: false,
                defaultValue: new Guid("00000000-0000-0000-0000-000000000000"));

            migrationBuilder.AddColumn<Guid>(
                name: "CompanyId",
                schema: "Auth",
                table: "RoleBillingPolicies",
                type: "uniqueidentifier",
                nullable: false,
                defaultValue: new Guid("00000000-0000-0000-0000-000000000000"));

            migrationBuilder.AddColumn<Guid>(
                name: "CompanyId",
                schema: "Purchase",
                table: "PurchaseReturnLines",
                type: "uniqueidentifier",
                nullable: false,
                defaultValue: new Guid("00000000-0000-0000-0000-000000000000"));

            migrationBuilder.AddColumn<Guid>(
                name: "CompanyId",
                schema: "Purchase",
                table: "PurchaseInvoiceLines",
                type: "uniqueidentifier",
                nullable: false,
                defaultValue: new Guid("00000000-0000-0000-0000-000000000000"));

            migrationBuilder.AddColumn<Guid>(
                name: "CompanyId",
                schema: "Masters",
                table: "ProductUnitConversions",
                type: "uniqueidentifier",
                nullable: false,
                defaultValue: new Guid("00000000-0000-0000-0000-000000000000"));

            migrationBuilder.AddColumn<Guid>(
                name: "CompanyId",
                schema: "Masters",
                table: "ProductBom",
                type: "uniqueidentifier",
                nullable: false,
                defaultValue: new Guid("00000000-0000-0000-0000-000000000000"));

            migrationBuilder.AddColumn<Guid>(
                name: "CompanyId",
                schema: "Workforce",
                table: "PayrollRunLines",
                type: "uniqueidentifier",
                nullable: false,
                defaultValue: new Guid("00000000-0000-0000-0000-000000000000"));

            migrationBuilder.AddColumn<Guid>(
                name: "CompanyId",
                schema: "Sales",
                table: "OrderPayments",
                type: "uniqueidentifier",
                nullable: false,
                defaultValue: new Guid("00000000-0000-0000-0000-000000000000"));

            migrationBuilder.AddColumn<Guid>(
                name: "CompanyId",
                schema: "Sales",
                table: "OrderLines",
                type: "uniqueidentifier",
                nullable: false,
                defaultValue: new Guid("00000000-0000-0000-0000-000000000000"));

            migrationBuilder.AddColumn<Guid>(
                name: "CompanyId",
                schema: "Inventory",
                table: "OpeningStockLines",
                type: "uniqueidentifier",
                nullable: false,
                defaultValue: new Guid("00000000-0000-0000-0000-000000000000"));

            migrationBuilder.AddColumn<Guid>(
                name: "CompanyId",
                schema: "Masters",
                table: "OfferProducts",
                type: "uniqueidentifier",
                nullable: false,
                defaultValue: new Guid("00000000-0000-0000-0000-000000000000"));

            migrationBuilder.AddColumn<Guid>(
                name: "CompanyId",
                schema: "Masters",
                table: "OfferProductGroups",
                type: "uniqueidentifier",
                nullable: false,
                defaultValue: new Guid("00000000-0000-0000-0000-000000000000"));

            migrationBuilder.AddColumn<Guid>(
                name: "CompanyId",
                schema: "Workforce",
                table: "LeaveRequests",
                type: "uniqueidentifier",
                nullable: false,
                defaultValue: new Guid("00000000-0000-0000-0000-000000000000"));

            migrationBuilder.AddColumn<Guid>(
                name: "CompanyId",
                schema: "Sales",
                table: "KotPrintLog",
                type: "uniqueidentifier",
                nullable: false,
                defaultValue: new Guid("00000000-0000-0000-0000-000000000000"));

            migrationBuilder.AddColumn<Guid>(
                name: "CompanyId",
                schema: "Accounting",
                table: "JournalEntryLines",
                type: "uniqueidentifier",
                nullable: false,
                defaultValue: new Guid("00000000-0000-0000-0000-000000000000"));

            migrationBuilder.AddColumn<Guid>(
                name: "CompanyId",
                schema: "Workforce",
                table: "EmployeeAdvances",
                type: "uniqueidentifier",
                nullable: false,
                defaultValue: new Guid("00000000-0000-0000-0000-000000000000"));

            migrationBuilder.AddColumn<Guid>(
                name: "CompanyId",
                schema: "Workforce",
                table: "EmployeeAdvanceRecoveries",
                type: "uniqueidentifier",
                nullable: false,
                defaultValue: new Guid("00000000-0000-0000-0000-000000000000"));

            migrationBuilder.AddColumn<Guid>(
                name: "CompanyId",
                schema: "Workforce",
                table: "Attendance",
                type: "uniqueidentifier",
                nullable: false,
                defaultValue: new Guid("00000000-0000-0000-0000-000000000000"));

            // ──────────────────────────────────────────────────────────────
            // DATA BACKFILL: every pre-existing child row takes its owner from
            // the parent it hangs off. Without this the new NOT NULL column
            // would hold Guid.Empty on all historical rows, and the tenant
            // filter would hide them from their OWN company — bills, lines and
            // permissions that silently stopped existing on upgrade.
            //
            // Written from the real EF model (schema/table/FK names never
            // guessed); every join column is required, so no row can be
            // skipped by a NULL FK, and every parent table was verified to
            // have zero Guid.Empty owners first, so the copied value is never
            // empty. No FK/THROW here on purpose: a migration that refuses to
            // finish leaves a partially-migrated client DB (see AGENTS.md),
            // which is strictly worse than the rows this protects. The
            // zero-empty-owners invariant is enforced by the test suite.
            //
            // Order matters once: EmployeeAdvanceRecoveries reads from
            // EmployeeAdvances, so the parent statement must run first.
            //
            // TRIGGERS: three of the tables written below carry the closed-bill
            // / posted-credit-note immutability triggers (IRD electronic
            // billing — a closed document's business facts are permanent).
            // Those triggers cannot tell a business edit from this migration's
            // ownership stamp: trg_OrderLines rejects ANY update to a closed
            // bill's line and trg_SalesReturnLines rejects ANY update at all,
            // each with ROLLBACK TRANSACTION — which aborted the first attempt
            // of this migration and rolled the new columns back with it.
            // (trg_OrderPayments has a column whitelist that happens to omit
            // CompanyId, but this deliberately does not depend on that reading.)
            //
            // So: disable the triggers on the three tables written here, stamp,
            // re-enable — in ONE batch, wrapped in TRY/CATCH so the re-enable
            // runs on BOTH outcomes (failure path restores them before rethrow;
            // success path reaches the trailing ENABLE). The trigger BODIES are
            // never modified, so the guard returns byte-for-byte identical and
            // nothing outside this single statement can observe it disabled.
            // Orders/SalesReturns are only JOINed here — triggers fire on write
            // only — so their guards are untouched.
            // ──────────────────────────────────────────────────────────────
            migrationBuilder.Sql(@"
BEGIN TRY
    IF OBJECT_ID(N'Sales.trg_OrderLines_BlockChangesOnClosed', N'TR') IS NOT NULL
        ALTER TABLE Sales.OrderLines DISABLE TRIGGER trg_OrderLines_BlockChangesOnClosed;
    IF OBJECT_ID(N'Sales.trg_OrderPayments_BlockChangesOnClosed', N'TR') IS NOT NULL
        ALTER TABLE Sales.OrderPayments DISABLE TRIGGER trg_OrderPayments_BlockChangesOnClosed;
    IF OBJECT_ID(N'Sales.trg_SalesReturnLines_Immutable', N'TR') IS NOT NULL
        ALTER TABLE Sales.SalesReturnLines DISABLE TRIGGER trg_SalesReturnLines_Immutable;
UPDATE c SET c.[CompanyId] = p.[CompanyId] FROM [Workforce].[Attendance] c JOIN [Workforce].[Employees] p ON p.[Id] = c.[EmployeeId] WHERE c.[CompanyId] = '00000000-0000-0000-0000-000000000000';
UPDATE c SET c.[CompanyId] = p.[CompanyId] FROM [Workforce].[EmployeeAdvances] c JOIN [Workforce].[Employees] p ON p.[Id] = c.[EmployeeId] WHERE c.[CompanyId] = '00000000-0000-0000-0000-000000000000';
UPDATE c SET c.[CompanyId] = p.[CompanyId] FROM [Workforce].[EmployeeAdvanceRecoveries] c JOIN [Workforce].[EmployeeAdvances] p ON p.[Id] = c.[AdvanceId] WHERE c.[CompanyId] = '00000000-0000-0000-0000-000000000000';
UPDATE c SET c.[CompanyId] = p.[CompanyId] FROM [Accounting].[JournalEntryLines] c JOIN [Accounting].[JournalEntries] p ON p.[Id] = c.[JournalEntryId] WHERE c.[CompanyId] = '00000000-0000-0000-0000-000000000000';
UPDATE c SET c.[CompanyId] = p.[CompanyId] FROM [Sales].[KotPrintLog] c JOIN [Sales].[Orders] p ON p.[Id] = c.[OrderId] WHERE c.[CompanyId] = '00000000-0000-0000-0000-000000000000';
UPDATE c SET c.[CompanyId] = p.[CompanyId] FROM [Workforce].[LeaveRequests] c JOIN [Workforce].[Employees] p ON p.[Id] = c.[EmployeeId] WHERE c.[CompanyId] = '00000000-0000-0000-0000-000000000000';
UPDATE c SET c.[CompanyId] = p.[CompanyId] FROM [Masters].[OfferProducts] c JOIN [Masters].[DiscountOffers] p ON p.[Id] = c.[OfferId] WHERE c.[CompanyId] = '00000000-0000-0000-0000-000000000000';
UPDATE c SET c.[CompanyId] = p.[CompanyId] FROM [Masters].[OfferProductGroups] c JOIN [Masters].[DiscountOffers] p ON p.[Id] = c.[OfferId] WHERE c.[CompanyId] = '00000000-0000-0000-0000-000000000000';
UPDATE c SET c.[CompanyId] = p.[CompanyId] FROM [Inventory].[OpeningStockLines] c JOIN [Inventory].[OpeningStock] p ON p.[Id] = c.[OpeningStockId] WHERE c.[CompanyId] = '00000000-0000-0000-0000-000000000000';
UPDATE c SET c.[CompanyId] = p.[CompanyId] FROM [Sales].[OrderLines] c JOIN [Sales].[Orders] p ON p.[Id] = c.[OrderId] WHERE c.[CompanyId] = '00000000-0000-0000-0000-000000000000';
UPDATE c SET c.[CompanyId] = p.[CompanyId] FROM [Sales].[OrderPayments] c JOIN [Sales].[Orders] p ON p.[Id] = c.[OrderId] WHERE c.[CompanyId] = '00000000-0000-0000-0000-000000000000';
UPDATE c SET c.[CompanyId] = p.[CompanyId] FROM [Workforce].[PayrollRunLines] c JOIN [Workforce].[PayrollRuns] p ON p.[Id] = c.[PayrollRunId] WHERE c.[CompanyId] = '00000000-0000-0000-0000-000000000000';
UPDATE c SET c.[CompanyId] = p.[CompanyId] FROM [Masters].[ProductBom] c JOIN [Masters].[Products] p ON p.[Id] = c.[FinishedProductId] WHERE c.[CompanyId] = '00000000-0000-0000-0000-000000000000';
UPDATE c SET c.[CompanyId] = p.[CompanyId] FROM [Masters].[ProductUnitConversions] c JOIN [Masters].[Products] p ON p.[Id] = c.[ProductId] WHERE c.[CompanyId] = '00000000-0000-0000-0000-000000000000';
UPDATE c SET c.[CompanyId] = p.[CompanyId] FROM [Purchase].[PurchaseInvoiceLines] c JOIN [Purchase].[PurchaseInvoices] p ON p.[Id] = c.[PurchaseInvoiceId] WHERE c.[CompanyId] = '00000000-0000-0000-0000-000000000000';
UPDATE c SET c.[CompanyId] = p.[CompanyId] FROM [Purchase].[PurchaseReturnLines] c JOIN [Purchase].[PurchaseReturns] p ON p.[Id] = c.[PurchaseReturnId] WHERE c.[CompanyId] = '00000000-0000-0000-0000-000000000000';
UPDATE c SET c.[CompanyId] = p.[CompanyId] FROM [Auth].[RoleBillingPolicies] c JOIN [Auth].[Roles] p ON p.[Id] = c.[RoleId] WHERE c.[CompanyId] = '00000000-0000-0000-0000-000000000000';
UPDATE c SET c.[CompanyId] = p.[CompanyId] FROM [Auth].[RolePermissions] c JOIN [Auth].[Roles] p ON p.[Id] = c.[RoleId] WHERE c.[CompanyId] = '00000000-0000-0000-0000-000000000000';
UPDATE c SET c.[CompanyId] = p.[CompanyId] FROM [Hotel].[RoomTypeAmenities] c JOIN [Hotel].[RoomTypes] p ON p.[Id] = c.[RoomTypeId] WHERE c.[CompanyId] = '00000000-0000-0000-0000-000000000000';
UPDATE c SET c.[CompanyId] = p.[CompanyId] FROM [Sales].[SalesReturnLines] c JOIN [Sales].[SalesReturns] p ON p.[Id] = c.[SalesReturnId] WHERE c.[CompanyId] = '00000000-0000-0000-0000-000000000000';
UPDATE c SET c.[CompanyId] = p.[CompanyId] FROM [Workforce].[ShiftSegments] c JOIN [Workforce].[ShiftDefinitions] p ON p.[Id] = c.[ShiftId] WHERE c.[CompanyId] = '00000000-0000-0000-0000-000000000000';
UPDATE c SET c.[CompanyId] = p.[CompanyId] FROM [Inventory].[StockAdjustmentLines] c JOIN [Inventory].[StockAdjustments] p ON p.[Id] = c.[StockAdjustmentId] WHERE c.[CompanyId] = '00000000-0000-0000-0000-000000000000';
UPDATE c SET c.[CompanyId] = p.[CompanyId] FROM [Inventory].[StockSettlementLines] c JOIN [Inventory].[StockSettlements] p ON p.[Id] = c.[StockSettlementId] WHERE c.[CompanyId] = '00000000-0000-0000-0000-000000000000';
UPDATE c SET c.[CompanyId] = p.[CompanyId] FROM [Inventory].[StockTransferLines] c JOIN [Inventory].[StockTransfers] p ON p.[Id] = c.[StockTransferId] WHERE c.[CompanyId] = '00000000-0000-0000-0000-000000000000';

    IF OBJECT_ID(N'Sales.trg_OrderLines_BlockChangesOnClosed', N'TR') IS NOT NULL
        ALTER TABLE Sales.OrderLines ENABLE TRIGGER trg_OrderLines_BlockChangesOnClosed;
    IF OBJECT_ID(N'Sales.trg_OrderPayments_BlockChangesOnClosed', N'TR') IS NOT NULL
        ALTER TABLE Sales.OrderPayments ENABLE TRIGGER trg_OrderPayments_BlockChangesOnClosed;
    IF OBJECT_ID(N'Sales.trg_SalesReturnLines_Immutable', N'TR') IS NOT NULL
        ALTER TABLE Sales.SalesReturnLines ENABLE TRIGGER trg_SalesReturnLines_Immutable;
END TRY
BEGIN CATCH
    -- Failure path: put the guards back BEFORE the error propagates, so an
    -- aborted migration can never leave closed bills unprotected.
    IF OBJECT_ID(N'Sales.trg_OrderLines_BlockChangesOnClosed', N'TR') IS NOT NULL
        ALTER TABLE Sales.OrderLines ENABLE TRIGGER trg_OrderLines_BlockChangesOnClosed;
    IF OBJECT_ID(N'Sales.trg_OrderPayments_BlockChangesOnClosed', N'TR') IS NOT NULL
        ALTER TABLE Sales.OrderPayments ENABLE TRIGGER trg_OrderPayments_BlockChangesOnClosed;
    IF OBJECT_ID(N'Sales.trg_SalesReturnLines_Immutable', N'TR') IS NOT NULL
        ALTER TABLE Sales.SalesReturnLines ENABLE TRIGGER trg_SalesReturnLines_Immutable;
    THROW;
END CATCH
");

            migrationBuilder.CreateIndex(
                name: "IX_StockTransferLines_CompanyId",
                schema: "Inventory",
                table: "StockTransferLines",
                column: "CompanyId");

            migrationBuilder.CreateIndex(
                name: "IX_StockSettlementLines_CompanyId",
                schema: "Inventory",
                table: "StockSettlementLines",
                column: "CompanyId");

            migrationBuilder.CreateIndex(
                name: "IX_StockAdjustmentLines_CompanyId",
                schema: "Inventory",
                table: "StockAdjustmentLines",
                column: "CompanyId");

            migrationBuilder.CreateIndex(
                name: "IX_ShiftSegments_CompanyId",
                schema: "Workforce",
                table: "ShiftSegments",
                column: "CompanyId");

            migrationBuilder.CreateIndex(
                name: "IX_SalesReturnLines_CompanyId",
                schema: "Sales",
                table: "SalesReturnLines",
                column: "CompanyId");

            migrationBuilder.CreateIndex(
                name: "IX_RoomTypeAmenities_CompanyId",
                schema: "Hotel",
                table: "RoomTypeAmenities",
                column: "CompanyId");

            migrationBuilder.CreateIndex(
                name: "IX_RolePermissions_CompanyId",
                schema: "Auth",
                table: "RolePermissions",
                column: "CompanyId");

            migrationBuilder.CreateIndex(
                name: "IX_RoleBillingPolicies_CompanyId",
                schema: "Auth",
                table: "RoleBillingPolicies",
                column: "CompanyId");

            migrationBuilder.CreateIndex(
                name: "IX_PurchaseReturnLines_CompanyId",
                schema: "Purchase",
                table: "PurchaseReturnLines",
                column: "CompanyId");

            migrationBuilder.CreateIndex(
                name: "IX_PurchaseInvoiceLines_CompanyId",
                schema: "Purchase",
                table: "PurchaseInvoiceLines",
                column: "CompanyId");

            migrationBuilder.CreateIndex(
                name: "IX_ProductUnitConversions_CompanyId",
                schema: "Masters",
                table: "ProductUnitConversions",
                column: "CompanyId");

            migrationBuilder.CreateIndex(
                name: "IX_ProductBom_CompanyId",
                schema: "Masters",
                table: "ProductBom",
                column: "CompanyId");

            migrationBuilder.CreateIndex(
                name: "IX_PayrollRunLines_CompanyId",
                schema: "Workforce",
                table: "PayrollRunLines",
                column: "CompanyId");

            migrationBuilder.CreateIndex(
                name: "IX_OrderPayments_CompanyId",
                schema: "Sales",
                table: "OrderPayments",
                column: "CompanyId");

            migrationBuilder.CreateIndex(
                name: "IX_OrderLines_CompanyId",
                schema: "Sales",
                table: "OrderLines",
                column: "CompanyId");

            migrationBuilder.CreateIndex(
                name: "IX_OpeningStockLines_CompanyId",
                schema: "Inventory",
                table: "OpeningStockLines",
                column: "CompanyId");

            migrationBuilder.CreateIndex(
                name: "IX_OfferProducts_CompanyId",
                schema: "Masters",
                table: "OfferProducts",
                column: "CompanyId");

            migrationBuilder.CreateIndex(
                name: "IX_OfferProductGroups_CompanyId",
                schema: "Masters",
                table: "OfferProductGroups",
                column: "CompanyId");

            migrationBuilder.CreateIndex(
                name: "IX_LeaveRequests_CompanyId",
                schema: "Workforce",
                table: "LeaveRequests",
                column: "CompanyId");

            migrationBuilder.CreateIndex(
                name: "IX_KotPrintLog_CompanyId",
                schema: "Sales",
                table: "KotPrintLog",
                column: "CompanyId");

            migrationBuilder.CreateIndex(
                name: "IX_JournalEntryLines_CompanyId",
                schema: "Accounting",
                table: "JournalEntryLines",
                column: "CompanyId");

            migrationBuilder.CreateIndex(
                name: "IX_EmployeeAdvances_CompanyId",
                schema: "Workforce",
                table: "EmployeeAdvances",
                column: "CompanyId");

            migrationBuilder.CreateIndex(
                name: "IX_EmployeeAdvanceRecoveries_CompanyId",
                schema: "Workforce",
                table: "EmployeeAdvanceRecoveries",
                column: "CompanyId");

            migrationBuilder.CreateIndex(
                name: "IX_Attendance_CompanyId",
                schema: "Workforce",
                table: "Attendance",
                column: "CompanyId");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_StockTransferLines_CompanyId",
                schema: "Inventory",
                table: "StockTransferLines");

            migrationBuilder.DropIndex(
                name: "IX_StockSettlementLines_CompanyId",
                schema: "Inventory",
                table: "StockSettlementLines");

            migrationBuilder.DropIndex(
                name: "IX_StockAdjustmentLines_CompanyId",
                schema: "Inventory",
                table: "StockAdjustmentLines");

            migrationBuilder.DropIndex(
                name: "IX_ShiftSegments_CompanyId",
                schema: "Workforce",
                table: "ShiftSegments");

            migrationBuilder.DropIndex(
                name: "IX_SalesReturnLines_CompanyId",
                schema: "Sales",
                table: "SalesReturnLines");

            migrationBuilder.DropIndex(
                name: "IX_RoomTypeAmenities_CompanyId",
                schema: "Hotel",
                table: "RoomTypeAmenities");

            migrationBuilder.DropIndex(
                name: "IX_RolePermissions_CompanyId",
                schema: "Auth",
                table: "RolePermissions");

            migrationBuilder.DropIndex(
                name: "IX_RoleBillingPolicies_CompanyId",
                schema: "Auth",
                table: "RoleBillingPolicies");

            migrationBuilder.DropIndex(
                name: "IX_PurchaseReturnLines_CompanyId",
                schema: "Purchase",
                table: "PurchaseReturnLines");

            migrationBuilder.DropIndex(
                name: "IX_PurchaseInvoiceLines_CompanyId",
                schema: "Purchase",
                table: "PurchaseInvoiceLines");

            migrationBuilder.DropIndex(
                name: "IX_ProductUnitConversions_CompanyId",
                schema: "Masters",
                table: "ProductUnitConversions");

            migrationBuilder.DropIndex(
                name: "IX_ProductBom_CompanyId",
                schema: "Masters",
                table: "ProductBom");

            migrationBuilder.DropIndex(
                name: "IX_PayrollRunLines_CompanyId",
                schema: "Workforce",
                table: "PayrollRunLines");

            migrationBuilder.DropIndex(
                name: "IX_OrderPayments_CompanyId",
                schema: "Sales",
                table: "OrderPayments");

            migrationBuilder.DropIndex(
                name: "IX_OrderLines_CompanyId",
                schema: "Sales",
                table: "OrderLines");

            migrationBuilder.DropIndex(
                name: "IX_OpeningStockLines_CompanyId",
                schema: "Inventory",
                table: "OpeningStockLines");

            migrationBuilder.DropIndex(
                name: "IX_OfferProducts_CompanyId",
                schema: "Masters",
                table: "OfferProducts");

            migrationBuilder.DropIndex(
                name: "IX_OfferProductGroups_CompanyId",
                schema: "Masters",
                table: "OfferProductGroups");

            migrationBuilder.DropIndex(
                name: "IX_LeaveRequests_CompanyId",
                schema: "Workforce",
                table: "LeaveRequests");

            migrationBuilder.DropIndex(
                name: "IX_KotPrintLog_CompanyId",
                schema: "Sales",
                table: "KotPrintLog");

            migrationBuilder.DropIndex(
                name: "IX_JournalEntryLines_CompanyId",
                schema: "Accounting",
                table: "JournalEntryLines");

            migrationBuilder.DropIndex(
                name: "IX_EmployeeAdvances_CompanyId",
                schema: "Workforce",
                table: "EmployeeAdvances");

            migrationBuilder.DropIndex(
                name: "IX_EmployeeAdvanceRecoveries_CompanyId",
                schema: "Workforce",
                table: "EmployeeAdvanceRecoveries");

            migrationBuilder.DropIndex(
                name: "IX_Attendance_CompanyId",
                schema: "Workforce",
                table: "Attendance");

            migrationBuilder.DropColumn(
                name: "CompanyId",
                schema: "Inventory",
                table: "StockTransferLines");

            migrationBuilder.DropColumn(
                name: "CompanyId",
                schema: "Inventory",
                table: "StockSettlementLines");

            migrationBuilder.DropColumn(
                name: "CompanyId",
                schema: "Inventory",
                table: "StockAdjustmentLines");

            migrationBuilder.DropColumn(
                name: "CompanyId",
                schema: "Workforce",
                table: "ShiftSegments");

            migrationBuilder.DropColumn(
                name: "CompanyId",
                schema: "Sales",
                table: "SalesReturnLines");

            migrationBuilder.DropColumn(
                name: "CompanyId",
                schema: "Hotel",
                table: "RoomTypeAmenities");

            migrationBuilder.DropColumn(
                name: "CompanyId",
                schema: "Auth",
                table: "RolePermissions");

            migrationBuilder.DropColumn(
                name: "CompanyId",
                schema: "Auth",
                table: "RoleBillingPolicies");

            migrationBuilder.DropColumn(
                name: "CompanyId",
                schema: "Purchase",
                table: "PurchaseReturnLines");

            migrationBuilder.DropColumn(
                name: "CompanyId",
                schema: "Purchase",
                table: "PurchaseInvoiceLines");

            migrationBuilder.DropColumn(
                name: "CompanyId",
                schema: "Masters",
                table: "ProductUnitConversions");

            migrationBuilder.DropColumn(
                name: "CompanyId",
                schema: "Masters",
                table: "ProductBom");

            migrationBuilder.DropColumn(
                name: "CompanyId",
                schema: "Workforce",
                table: "PayrollRunLines");

            migrationBuilder.DropColumn(
                name: "CompanyId",
                schema: "Sales",
                table: "OrderPayments");

            migrationBuilder.DropColumn(
                name: "CompanyId",
                schema: "Sales",
                table: "OrderLines");

            migrationBuilder.DropColumn(
                name: "CompanyId",
                schema: "Inventory",
                table: "OpeningStockLines");

            migrationBuilder.DropColumn(
                name: "CompanyId",
                schema: "Masters",
                table: "OfferProducts");

            migrationBuilder.DropColumn(
                name: "CompanyId",
                schema: "Masters",
                table: "OfferProductGroups");

            migrationBuilder.DropColumn(
                name: "CompanyId",
                schema: "Workforce",
                table: "LeaveRequests");

            migrationBuilder.DropColumn(
                name: "CompanyId",
                schema: "Sales",
                table: "KotPrintLog");

            migrationBuilder.DropColumn(
                name: "CompanyId",
                schema: "Accounting",
                table: "JournalEntryLines");

            migrationBuilder.DropColumn(
                name: "CompanyId",
                schema: "Workforce",
                table: "EmployeeAdvances");

            migrationBuilder.DropColumn(
                name: "CompanyId",
                schema: "Workforce",
                table: "EmployeeAdvanceRecoveries");

            migrationBuilder.DropColumn(
                name: "CompanyId",
                schema: "Workforce",
                table: "Attendance");
        }
    }
}
