namespace MasterPOS.Application.Purchase;

public interface IPurchaseInvoiceService
{
    Task<PurchaseInvoiceDto> CreateAsync(CreatePurchaseInvoiceRequest request, CancellationToken ct = default);
    Task<PurchaseInvoiceDto> GetAsync(Guid id, CancellationToken ct = default);
    Task<IReadOnlyList<PurchaseInvoiceDto>> ListAsync(string? status = null, CancellationToken ct = default);

    /// <summary>Previews the next invoice number for a date without consuming the serial.</summary>
    Task<NextPurchaseInvoiceNumberDto> GetNextNumberAsync(DateOnly invoiceDate, CancellationToken ct = default);

    /// <summary>Edits the captions of a Draft invoice (supplier, both dates,
    /// reference, terms, narration). The invoice number is never reassigned.</summary>
    Task<PurchaseInvoiceDto> UpdateHeaderAsync(Guid invoiceId, UpdatePurchaseInvoiceHeaderRequest request, CancellationToken ct = default);

    Task<PurchaseInvoiceDto> AddLineAsync(Guid invoiceId, AddPurchaseInvoiceLineRequest request, CancellationToken ct = default);
    Task<PurchaseInvoiceDto> UpdateLineAsync(Guid invoiceId, Guid lineId, UpdatePurchaseInvoiceLineRequest request, CancellationToken ct = default);
    Task<PurchaseInvoiceDto> RemoveLineAsync(Guid invoiceId, Guid lineId, CancellationToken ct = default);

    /// <summary>Locks the invoice and writes a stock-IN entry for every line — the invoice's
    /// Draft → Posted transition is the moment the goods are treated as received.</summary>
    Task<PurchaseInvoiceDto> PostAsync(Guid invoiceId, CancellationToken ct = default);

    /// <summary>Draft only — a Posted invoice has already moved stock, so a Purchase Return
    /// is the correct way to reverse it, not cancellation.</summary>
    Task<PurchaseInvoiceDto> CancelAsync(Guid invoiceId, CancellationToken ct = default);

    /// <summary>Records a payment against a Posted invoice: bumps the invoice's
    /// running AmountPaid AND writes the full ledger trail in one transaction —
    /// an Accounting.PartyPayments "Payment Entry" row (date-stamped, with the
    /// acting user on CreatedByUserId) plus an auto-posted journal
    /// (Dr Sundry Creditors / Cr Cash, Bank, or Cheques Issued for an issued
    /// cheque) so the supplier's due on the party ledger falls the moment money
    /// leaves; an issued cheque then moves from Cheques Issued to Bank only
    /// when the bank honours it.</summary>
    Task<PurchaseInvoiceDto> RecordPaymentAsync(Guid invoiceId, RecordPurchasePaymentRequest request, CancellationToken ct = default);
}
