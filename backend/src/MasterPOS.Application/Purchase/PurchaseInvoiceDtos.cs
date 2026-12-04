namespace MasterPOS.Application.Purchase;

public record PurchaseInvoiceLineDto(
    Guid Id, Guid? ProductId, string? ProductName, Guid? AccountId, string? AccountName, string? Description, Guid UnitId, string UnitName,
    decimal Quantity, decimal Rate, decimal DiscountPercent, string DiscountType, decimal DiscountValue,
    decimal VatPercent, decimal LineAmount);

public record PurchaseInvoiceDto(
    Guid Id, string InvoiceNumber, Guid SupplierId, string SupplierName, string? SupplierReferenceNo,
    DateOnly InvoiceDate, string? InvoiceDateBs, string? PaymentTerms, string BillType, string Mode, string DiscountType, decimal DiscountValue, string Status,
    decimal SubTotalAmount, decimal DiscountAmount, decimal VatAmount, decimal RoundOffAmount, decimal GrandTotalAmount,
    decimal AmountPaid, decimal AmountRemaining, string? Narration,
    string? ChequeBankName, string? ChequeNumber, DateOnly? ChequeDate,
    Guid? LedgerAccountId = null, string? LedgerAccountName = null, Guid? SubLedgerId = null, string? SubLedgerName = null,
    IReadOnlyList<PurchaseInvoiceLineDto>? Lines = null);

public record CreatePurchaseInvoiceRequest(
    Guid SupplierId, string? SupplierReferenceNo, DateOnly InvoiceDate, string? PaymentTerms, string? Narration,
    string? Mode = null, string? InvoiceDateBs = null, string? BillType = "Vat", string? DiscountType = null, decimal? DiscountValue = null,
    Guid? LedgerAccountId = null, Guid? SubLedgerId = null);

public record UpdatePurchaseInvoiceHeaderRequest(
    Guid SupplierId, DateOnly InvoiceDate, string? InvoiceDateBs, string? SupplierReferenceNo, string? PaymentTerms, string? Narration,
    string? Mode = null, string? BillType = "Vat", string? DiscountType = null, decimal? DiscountValue = null,
    Guid? LedgerAccountId = null, Guid? SubLedgerId = null);

/// <summary>Preview of the next invoice number ("PI-3-83/84") the entry screen
/// shows before a draft exists. Computing it never consumes the serial.</summary>
public record NextPurchaseInvoiceNumberDto(
    string InvoiceNumber, int Serial, string FiscalYear);

public record AddPurchaseInvoiceLineRequest(
    Guid? ProductId, Guid UnitId, decimal Quantity, decimal Rate, decimal DiscountPercent, decimal VatPercent,
    Guid? AccountId = null, string? Description = null, string? DiscountType = null, decimal? DiscountValue = null);

/// <param name="AccountId">Expense lines only, and only when it changes: an expense
/// line's ledger is picked per line, so re-picking one on edit has to be able to reach
/// the account. Omitted (null) on a product line, or when the expense ledger is unchanged.</param>
public record UpdatePurchaseInvoiceLineRequest(
    Guid UnitId, decimal Quantity, decimal Rate, decimal DiscountPercent, decimal VatPercent,
    Guid? AccountId = null, string? Description = null, string? DiscountType = null, decimal? DiscountValue = null);

public record RecordPurchasePaymentRequest(
    decimal Amount, string? PaymentMode = null,
    string? ChequeBankName = null, string? ChequeNumber = null, DateOnly? ChequeDate = null,
    Guid? BankAccountId = null);