namespace MasterPOS.Application.Sales;

public interface ISalesReturnService
{
    /// <summary>The day's paid bills that have not been returned yet.</summary>
    Task<IReadOnlyList<BillableSaleDto>> ListBillableAsync(DateOnly date, CancellationToken ct = default);

    /// <summary>Full bill detail (header + lines + totals) for the billing-style
    /// return entry screen. The bill must be paid and not already returned.</summary>
    Task<ReturnableBillDto> GetReturnableBillAsync(Guid orderId, CancellationToken ct = default);

    /// <summary>Preview of the next "CN-…" number (shared serial for both bill
    /// kinds) without consuming it.</summary>
    Task<NextCreditNoteNumberDto> GetNextCreditNoteNumberAsync(CancellationToken ct = default);

    /// <summary>Posts a full or partial-bill credit note. <c>lines</c> says how
    /// many of each bill line to return (null/empty = the whole bill): the
    /// returned lines are snapshotted, discount/VAT are prorated to the returned
    /// quantities, the original bill is stamped returned, the stock moves back
    /// in (StockLedgerEntry, ReferenceType.SalesReturn), and the sale's journal
    /// is reversed (line-for-line for a full return, proportionally for a
    /// partial one). The reason is mandatory.</summary>
    Task<SalesReturnDto> PostAsync(Guid orderId, string reason, IReadOnlyList<SalesReturnLineRequest>? lines, CancellationToken ct = default);

    Task<SalesReturnDto> GetAsync(Guid id, CancellationToken ct = default);

    /// <summary>Atomically increments a credit note's print count (original +
    ///  reprints) and returns the new count the reprint copy label derives
    ///  from ("Copy of Invoice (n)" for count − 1). Mirrors
    ///  OrderService.RegisterInvoicePrintAsync.</summary>
    Task<int> RegisterPrintAsync(Guid id, CancellationToken ct = default);

    Task<IReadOnlyList<SalesReturnDto>> ListAsync(DateOnly? fromDate = null, DateOnly? toDate = null, CancellationToken ct = default);
}