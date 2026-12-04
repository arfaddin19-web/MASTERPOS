namespace MasterPOS.Application.Inventory;

/// <summary>Stock-count/adjustment vouchers. The count sheet lists the
/// warehouse's stockable (Inventory/Raw) products with their computed
/// balance — either the full sheet (all items) or the requested products
/// only. You type what the count actually found and one Create posts every
/// difference to the ledger as an Adjustment reference, stamping an "SA-"
/// number. Save *is* the posting step, so there's no Draft/Edit — a mistake
/// is corrected with a new adjustment.</summary>
public interface IStockAdjustmentService
{
    Task<NextStockAdjustmentNumberDto> GetNextNumberAsync(DateOnly adjustmentDate, CancellationToken ct = default);
    Task<IReadOnlyList<StockAdjustmentCountDto>> GetCountSheetAsync(Guid warehouseId, IReadOnlyList<Guid>? productIds = null, CancellationToken ct = default);
    Task<StockAdjustmentDto> CreateAsync(CreateStockAdjustmentRequest request, CancellationToken ct = default);
    Task<StockAdjustmentDto> GetAsync(Guid id, CancellationToken ct = default);
    Task<IReadOnlyList<StockAdjustmentDto>> ListAsync(string? status = null, Guid? productId = null, Guid? warehouseId = null, CancellationToken ct = default);
}

/// <summary>Damaged/expired/lost stock write-off vouchers. A settlement
/// targets one warehouse: you pick the affected products and type how much of
/// each has to come out of stock, and the service posts one negative
/// StockLedgerEntry (ReferenceType=Settlement) per line in the same call — no
/// Draft. The write-off is done in the product's base unit (matching how the
/// balances are computed) and can never exceed the stock on hand.</summary>
public interface IStockSettlementService
{
    Task<NextStockSettlementNumberDto> GetNextNumberAsync(DateOnly settlementDate, CancellationToken ct = default);
    Task<IReadOnlyList<StockAdjustmentCountDto>> GetSettleSheetAsync(Guid warehouseId, IReadOnlyList<Guid>? productIds = null, CancellationToken ct = default);
    Task<StockSettlementDto> CreateAsync(CreateStockSettlementRequest request, CancellationToken ct = default);
    Task<StockSettlementDto> GetAsync(Guid id, CancellationToken ct = default);
    Task<IReadOnlyList<StockSettlementDto>> ListAsync(string? status = null, Guid? productId = null, Guid? warehouseId = null, CancellationToken ct = default);
}

/// <summary>An inter-warehouse stock movement voucher. Created Draft with its
/// "ST-" number stamped and no stock movement; the sender posts it to
/// InTransit (lines frozen, still no movement); the receiver's Confirm —
/// the step that actually moves stock — writes a TransferOut row at the
/// source warehouse and a TransferIn row at the destination for every line,
/// refusing to complete when the source hasn't got enough stock. A Draft or
/// InTransit transfer can be Cancelled; a Cancelled transfer never touched
/// stock.</summary>
public interface IStockTransferService
{
    Task<NextStockTransferNumberDto> GetNextNumberAsync(DateOnly transferDate, CancellationToken ct = default);
    Task<StockTransferDto> CreateAsync(CreateStockTransferRequest request, CancellationToken ct = default);
    Task<StockTransferDto> UpdateHeaderAsync(Guid id, UpdateStockTransferHeaderRequest request, CancellationToken ct = default);
    Task<StockTransferDto> AddLineAsync(Guid id, AddStockTransferLineRequest request, CancellationToken ct = default);
    Task<StockTransferDto> UpdateLineAsync(Guid id, Guid lineId, UpdateStockTransferLineRequest request, CancellationToken ct = default);
    Task<StockTransferDto> RemoveLineAsync(Guid id, Guid lineId, CancellationToken ct = default);
    Task<StockTransferDto> GetAsync(Guid id, CancellationToken ct = default);
    Task<IReadOnlyList<StockTransferDto>> ListAsync(string? status = null, CancellationToken ct = default);
    Task<StockTransferDto> PostAsync(Guid id, CancellationToken ct = default);
    Task<StockTransferDto> ConfirmAsync(Guid id, CancellationToken ct = default);
    Task<StockTransferDto> CancelAsync(Guid id, CancellationToken ct = default);
}

/// <summary>Opening-stock vouchers. A manual entry is created *and* posted in
/// one call: it stamps an "OS-" number, writes one OpeningStock ledger entry
/// per line, and refuses to open the same product/warehouse twice in one
/// fiscal year. The carry-forward flow previews the previous fiscal year's
/// closing stock (ledger balances up to the day before the opening date) and
/// creates an editable Draft voucher from it, which is later Posted the same
/// way. Posting also backfills a zero/unset product PurchasePrice with the
/// line's unit cost — the opening screen is often the first place a real
/// cost gets typed.</summary>
public interface IOpeningStockService
{
    Task<NextOpeningStockNumberDto> GetNextNumberAsync(DateOnly openingDate, CancellationToken ct = default);
    Task<CarryForwardPreviewDto> GetCarryForwardAsync(Guid warehouseId, DateOnly openingDate, CancellationToken ct = default);
    Task<OpeningStockDto> CreateAsync(CreateOpeningStockRequest request, CancellationToken ct = default);
    Task<OpeningStockDto> CreateDraftAsync(CreateOpeningStockRequest request, CancellationToken ct = default);
    Task<OpeningStockDto> UpdateAsync(Guid id, CreateOpeningStockRequest request, CancellationToken ct = default);
    Task<OpeningStockDto> PostAsync(Guid id, CancellationToken ct = default);
    Task<OpeningStockDto> GetAsync(Guid id, CancellationToken ct = default);
    Task<IReadOnlyList<OpeningStockDto>> ListAsync(CancellationToken ct = default);
}

/// <summary>Read-only queries over StockLedgerEntries — the Stock
/// Register / Item Ledger screen and the Reorder Suggestions screen.</summary>
public interface IStockReportService
{
    Task<IReadOnlyList<StockLedgerEntryDto>> GetLedgerAsync(
        Guid? productId = null, Guid? warehouseId = null,
        DateOnly? fromDate = null, DateOnly? toDate = null, CancellationToken ct = default);

    Task<IReadOnlyList<StockBalanceDto>> GetBalancesAsync(Guid? warehouseId = null, CancellationToken ct = default);

    Task<IReadOnlyList<StockSummaryRowDto>> GetStockSummaryAsync(
        DateOnly fromDate, DateOnly toDate, Guid? warehouseId = null, Guid? productId = null, CancellationToken ct = default);

    Task<IReadOnlyList<ReorderSuggestionDto>> GetReorderSuggestionsAsync(CancellationToken ct = default);
}

/// <summary>The one-time perpetual-inventory cutover entry:
/// Dr Stock in Hand / Cr Capital Account for the stock the business already
/// holds when perpetual starts. Posting is permanent by design — a preview
/// tells the screen what WOULD be posted (and, once done, what WAS), and
/// <see cref="PostAsync"/> refuses a second posting for any reason: once from
/// its own marker, again from the fact that Stock in Hand would no longer be
/// empty. Existing opening-stock vouchers never post a journal, so they
/// cannot double this up either.</summary>
public interface IOpeningStockValueService
{
    /// <summary>Value of stock as at <paramref name="asOfDate"/> plus the
    /// posted flag/details if the cutover entry already exists.</summary>
    Task<OpeningStockValueDto> PreviewAsync(DateOnly asOfDate, CancellationToken ct = default);

    /// <summary>Posts Dr Stock in Hand / Cr Capital Account in one
    /// transaction. Throws if already posted, if Stock in Hand carries any
    /// journal line, or if there is no positive stock value to book.</summary>
    Task<OpeningStockValueDto> PostAsync(DateOnly asOfDate, CancellationToken ct = default);
}

/// <summary>FIFO stock valuation (decision 11/26/2026): the value behind the
/// Stock in Hand ledger, tracked as receipt layers.
///
/// <list type="bullet">
/// <item><see cref="ReceiveAsync"/> — units arrive and become a new layer at
/// their receipt cost.</item>
/// <item><see cref="ConsumeAsync"/> — units leave and burn the OLDEST layers
/// first; anything the layers cannot cover (stock that predates the
/// perpetual cutover and was never valued) falls back to the product's
/// PurchasePrice, so a credit is never Rs.0 and never negative.</item>
/// <item><see cref="NextCostAsync"/> — the rate the next unit would be
/// valued at, used when units come back (a sales return) so what goes in
/// matches the logic that took it out.</item>
/// <item><see cref="ValueAsync"/> — Σ remaining × unit cost, the reportable
/// stock value.</item>
/// </list>
///
/// Every movement's journal amount comes from these methods rather than
/// being computed separately, which is what keeps
/// <c>Stock in Hand balance == Σ layers</c> checkable.</summary>
public interface IStockValueService
{
    /// <summary>Adds units as a new FIFO layer; returns the value booked.</summary>
    Task<decimal> ReceiveAsync(Guid warehouseId, Guid productId, decimal quantity, decimal unitCost,
        string referenceType, Guid referenceId, CancellationToken ct = default);

    /// <summary>Burns the oldest layers for the given units; returns what
    /// that cost. Layer shortfall falls back to the product's PurchasePrice.</summary>
    Task<decimal> ConsumeAsync(Guid warehouseId, Guid productId, decimal quantity,
        string referenceType, Guid referenceId, CancellationToken ct = default);

    /// <summary>Unit cost the next unit would carry: the oldest open layer's
    /// cost, else the product's PurchasePrice (uncut-over stock).</summary>
    Task<decimal> NextCostAsync(Guid warehouseId, Guid productId, CancellationToken ct = default);

    /// <summary>Current FIFO value of stock, optionally scoped to one
    /// warehouse and/or product.</summary>
    Task<decimal> ValueAsync(Guid? warehouseId = null, Guid? productId = null, CancellationToken ct = default);

    /// <summary>What ONE product's stock in ONE warehouse is worth right now —
    /// the single source every stock report must quote.
    ///
    /// FIFO layer value when layers exist; otherwise quantity × the product's
    /// PurchasePrice (stock that predates the perpetual cutover and was never
    /// layered). Returns the value AND the unit cost that value implies, so a
    /// screen can show a rate that actually multiplies back to its total.
    /// Two reports quoting different formulas is precisely how stock started
    /// looking "wrong", so both Stock Summary and Stock Valuation call this.</summary>
    Task<(decimal Value, decimal UnitCost)> ValuationForAsync(
        Guid productId, Guid warehouseId, decimal quantity, CancellationToken ct = default);
}
