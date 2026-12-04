namespace MasterPOS.Application.Sales;

/// <summary>A paid (closed) sales bill on a given day that can still be returned.
/// Bills already stamped ReturnedAtUtc are excluded server-side.</summary>
public record BillableSaleDto(
    Guid OrderId, string BillNo, string BillType, string OrderNumber,
    DateTime ClosedAtUtc, string? CustomerName, string? TerminalName,
    decimal GrandTotalAmount, int LineCount);

/// <summary>The next credit-note number ("CN-1-83/84") — preview only, the
/// serial is shared across both bill kinds, so it never consumes it.</summary>
public record NextCreditNoteNumberDto(string CreditNoteNumber, int Serial, string FiscalYearLabel);

public record SalesReturnLineDto(
    Guid Id, Guid ProductId, string ProductName, decimal Quantity, decimal UnitPrice, decimal LineTotalAmount);

public record SalesReturnDto(
    Guid Id, string CreditNoteNumber, Guid OrderId, DateOnly ReturnDate, string? ReturnDateBs,
    string Reason, string BillType, string OriginalBillNo, string? CustomerName, string? CustomerAddress,
    string? CustomerPhone, string? CustomerVatOrPanNumber, string? TerminalName,
    decimal SubTotalAmount, decimal DiscountAmount, decimal VatAmount, decimal RoundOffAmount, decimal GrandTotalAmount,
    DateTime ReturnedAtUtc, IReadOnlyList<SalesReturnLineDto> Lines,
    bool? CbmsSynced = null, string? CbmsSyncError = null);

public record SalesReturnLineRequest(Guid OrderLineId, decimal Quantity);

/// <summary>A full or partial return. <c>Lines</c> list the exact quantities to
/// return per bill line; an empty/null list means the whole bill is returned.</summary>
public record CreateSalesReturnRequest(Guid OrderId, string Reason, IReadOnlyList<SalesReturnLineRequest>? Lines);

/// <summary>One purchasable line on a returnable bill — fed straight into the
/// billing-style return entry screen so the operator can tick items/quantities
/// to return (partial) or take everything (full bill return).</summary>
public record ReturnableBillLineDto(
    Guid OrderLineId, Guid ProductId, string ProductName, decimal Quantity, decimal UnitPrice,
    decimal LineTotalAmount, bool IsVatApplicable, string ProductType, bool IsRecipe);

/// <summary>Full detail of a paid bill that is being returned — the header, the
/// totals used to compute prorated discount/VAT on a partial return, the
/// company VAT rate, and every buyable line with its bill quantity.</summary>
public record ReturnableBillDto(
    Guid OrderId, string OrderNumber, string BillNo, string BillType,
    DateTime ClosedAtUtc, string? CustomerName, string? TerminalName,
    decimal SubTotalAmount, decimal DiscountAmount, decimal VatAmount, decimal RoundOffAmount, decimal GrandTotalAmount,
    decimal VatRatePercent, IReadOnlyList<ReturnableBillLineDto> Lines);