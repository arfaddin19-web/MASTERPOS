namespace MasterPOS.Application.Purchase;

public record PurchaseReturnLineDto(
    Guid Id, Guid? ProductId, string? ProductName, Guid? AccountId, string? AccountName, string? Description, Guid UnitId, string UnitName,
    decimal Quantity, decimal Rate, decimal DiscountPercent, string DiscountType, decimal DiscountValue,
    decimal VatPercent, decimal LineAmount);

public record PurchaseReturnDto(
    Guid Id, string ReturnNumber, Guid SupplierId, string SupplierName, Guid? OriginalPurchaseInvoiceId,
    string? RefInvoiceNumber, DateOnly ReturnDate, string? ReturnDateBs, string BillType, string Mode,
    string DiscountType, decimal DiscountValue, string Status,
    decimal SubTotalAmount, decimal DiscountAmount, decimal VatAmount, decimal RoundOffAmount, decimal GrandTotalAmount,
    string? Narration, IReadOnlyList<PurchaseReturnLineDto> Lines);

public record CreatePurchaseReturnRequest(
    Guid SupplierId, Guid? OriginalPurchaseInvoiceId, DateOnly ReturnDate, string? ReturnDateBs,
    string? BillType, string? DiscountType, decimal? DiscountValue, string? Narration,
    string? Mode = null);

public record UpdatePurchaseReturnHeaderRequest(
    Guid SupplierId, Guid? OriginalPurchaseInvoiceId, DateOnly ReturnDate, string? ReturnDateBs,
    string? BillType, string? DiscountType, decimal? DiscountValue, string? Narration,
    string? Mode = null);

public record AddPurchaseReturnLineRequest(
    Guid? ProductId, Guid UnitId, decimal Quantity, decimal Rate, decimal VatPercent,
    decimal DiscountPercent = 0, Guid? AccountId = null, string? Description = null, string? DiscountType = null, decimal? DiscountValue = null);

public record UpdatePurchaseReturnLineRequest(
    Guid UnitId, decimal Quantity, decimal Rate, decimal VatPercent,
    decimal DiscountPercent = 0, string? Description = null, string? DiscountType = null, decimal? DiscountValue = null);

public record NextPurchaseReturnNumberDto(string ReturnNumber, int Serial, string FiscalYear);

/// <summary>One line of a posted purchase invoice that is still returnable.
/// Trading lines carry a Product; NonTrading lines carry an Expense-ledger
/// Account and are capped by amount instead of by base-unit quantity.</summary>
public record ReturnableItemDto(
    Guid? ProductId, string? ProductName, Guid? AccountId, string? AccountName, string? Description,
    Guid BaseUnitId, string BaseUnitName,
    decimal QuantityPurchased, decimal QuantityReturned, decimal QuantityRemaining,
    decimal Rate, decimal VatPercent);

public record ReturnableItemsDto(Guid InvoiceId, IReadOnlyList<ReturnableItemDto> Items);