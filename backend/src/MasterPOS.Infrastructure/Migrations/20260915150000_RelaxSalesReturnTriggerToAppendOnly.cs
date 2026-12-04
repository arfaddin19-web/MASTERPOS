using MasterPOS.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace MasterPOS.Infrastructure.Migrations;

/// <summary>
/// The first cut of trg_SalesReturns_Immutable rejected every UPDATE of a
/// posted credit note — including the app's own legitimate append-only link
/// to the auto-posted reversal journal (SalesReturnService.PostAsync stamps
/// JournalEntryId BEFORE the return's journal is inserted). Relax it to the
/// same append-only whitelist the Orders/OrderPayments triggers use: only
/// JournalEntryId plus the audit stamps may change; everything else stays
/// permanent.
/// </summary>
[DbContext(typeof(MasterPosDbContext))]
[Migration("20260915150000_RelaxSalesReturnTriggerToAppendOnly")]
public partial class RelaxSalesReturnTriggerToAppendOnly : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.Sql(@"
CREATE OR ALTER TRIGGER Sales.trg_SalesReturns_Immutable
ON Sales.SalesReturns
AFTER UPDATE, DELETE
AS
BEGIN
    SET NOCOUNT ON;

    IF EXISTS (SELECT 1 FROM INSERTED)
    BEGIN
        -- UPDATE event: reject anything outside the append-only set
        -- (JournalEntryId) and the audit stamps (ModifiedAtUtc,
        -- ModifiedByUserId).
        IF EXISTS (
            SELECT 1
            FROM DELETED d
            INNER JOIN INSERTED i ON i.Id = d.Id
            WHERE (
                    d.CompanyId <> i.CompanyId
                 OR d.BranchId <> i.BranchId
                 OR d.OrderId <> i.OrderId
                 OR d.CreditNoteNumber <> i.CreditNoteNumber
                 OR d.ReturnDate <> i.ReturnDate
                 OR ISNULL(d.ReturnDateBs, N'') <> ISNULL(i.ReturnDateBs, N'')
                 OR d.Reason <> i.Reason
                 OR d.BillType <> i.BillType
                 OR d.OriginalBillNo <> i.OriginalBillNo
                 OR ISNULL(d.CustomerName, N'') <> ISNULL(i.CustomerName, N'')
                 OR ISNULL(d.TerminalName, N'') <> ISNULL(i.TerminalName, N'')
                 OR d.SubTotalAmount <> i.SubTotalAmount
                 OR d.DiscountAmount <> i.DiscountAmount
                 OR d.VatAmount <> i.VatAmount
                 OR d.RoundOffAmount <> i.RoundOffAmount
                 OR d.GrandTotalAmount <> i.GrandTotalAmount
                 OR ISNULL(d.FiscalYearId, '00000000-0000-0000-0000-000000000000') <> ISNULL(i.FiscalYearId, '00000000-0000-0000-0000-000000000000')
                 OR d.ReturnedAtUtc <> i.ReturnedAtUtc
                 OR ISNULL(d.CreatedAtUtc, '1900-01-01') <> ISNULL(i.CreatedAtUtc, '1900-01-01')
                 OR ISNULL(d.CreatedByUserId, '00000000-0000-0000-0000-000000000000') <> ISNULL(i.CreatedByUserId, '00000000-0000-0000-0000-000000000000')
                 OR d.IsDeleted <> i.IsDeleted
              )
        )
        BEGIN
            RAISERROR(N'A posted credit note (sales return) can never be modified or deleted. Disable Sales.trg_SalesReturns_Immutable only with approval.', 16, 1);
            ROLLBACK TRANSACTION;
            RETURN;
        END
    END
    ELSE
    BEGIN
        -- DELETE event
        RAISERROR(N'A posted credit note (sales return) can never be modified or deleted. Disable Sales.trg_SalesReturns_Immutable only with approval.', 16, 1);
        ROLLBACK TRANSACTION;
        RETURN;
    END
END");
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.Sql(@"
CREATE OR ALTER TRIGGER Sales.trg_SalesReturns_Immutable
ON Sales.SalesReturns
AFTER UPDATE, DELETE
AS
BEGIN
    SET NOCOUNT ON;
    RAISERROR(N'A posted credit note (sales return) can never be modified or deleted. Disable Sales.trg_SalesReturns_Immutable only with approval.', 16, 1);
    ROLLBACK TRANSACTION;
    RETURN;
END");
    }
}