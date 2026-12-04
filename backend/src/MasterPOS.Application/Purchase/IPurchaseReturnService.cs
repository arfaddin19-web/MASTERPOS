namespace MasterPOS.Application.Purchase;

public interface IPurchaseReturnService
{
    Task<PurchaseReturnDto> CreateAsync(CreatePurchaseReturnRequest request, CancellationToken ct = default);
    Task<PurchaseReturnDto> GetAsync(Guid id, CancellationToken ct = default);
    Task<IReadOnlyList<PurchaseReturnDto>> ListAsync(string? status = null, CancellationToken ct = default);
    Task<NextPurchaseReturnNumberDto> GetNextNumberAsync(DateOnly returnDate, CancellationToken ct = default);
    Task<ReturnableItemsDto> GetReturnableAsync(Guid invoiceId, CancellationToken ct = default);

    Task<PurchaseReturnDto> UpdateHeaderAsync(Guid returnId, UpdatePurchaseReturnHeaderRequest request, CancellationToken ct = default);
    Task<PurchaseReturnDto> AddLineAsync(Guid returnId, AddPurchaseReturnLineRequest request, CancellationToken ct = default);
    Task<PurchaseReturnDto> UpdateLineAsync(Guid returnId, Guid lineId, UpdatePurchaseReturnLineRequest request, CancellationToken ct = default);
    Task<PurchaseReturnDto> RemoveLineAsync(Guid returnId, Guid lineId, CancellationToken ct = default);

    /// <summary>Locks the return, writes a stock-OUT entry for every line and
    /// posts the reversal journal (Dr Sundry Creditors, Cr Stock in Hand /
    /// Cost of Goods Sold, Cr Input VAT).</summary>
    Task<PurchaseReturnDto> PostAsync(Guid returnId, CancellationToken ct = default);
    Task<PurchaseReturnDto> CancelAsync(Guid returnId, CancellationToken ct = default);
}