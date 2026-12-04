namespace MasterPOS.Application.Inventory;

// ---- Stock Adjustment ----

public record StockAdjustmentCountDto(
    Guid ProductId,
    string ProductName,
    string UnitName,
    decimal Balance);

public record StockAdjustmentLineDto(
    Guid Id,
    Guid ProductId,
    string ProductName,
    decimal SystemQuantity,
    decimal CountedQuantity,
    decimal Variance);

public record StockAdjustmentDto(
    Guid Id,
    string AdjustmentNumber,
    Guid WarehouseId,
    string WarehouseName,
    DateOnly AdjustmentDate,
    string? AdjustmentDateBs,
    string? Narration,
    string Status,
    IReadOnlyList<StockAdjustmentLineDto> Lines);

public record CreateStockAdjustmentRequest(
    Guid WarehouseId,
    DateOnly AdjustmentDate,
    string? AdjustmentDateBs,
    string? Narration,
    IReadOnlyList<CreateStockAdjustmentLineRequest> Lines);

public record CreateStockAdjustmentLineRequest(
    Guid ProductId,
    decimal CountedQuantity);

public record NextStockAdjustmentNumberDto(
    string AdjustmentNumber,
    int Serial,
    string FiscalYear);

// ---- Stock Settlement (damaged/expired write-off) ----

public record StockSettlementLineDto(
    Guid Id,
    Guid ProductId,
    string ProductName,
    string UnitName,
    decimal SystemQuantity,
    decimal WriteOffQuantity,
    decimal RemainingQuantity,
    string? Reason);

public record StockSettlementDto(
    Guid Id,
    string SettlementNumber,
    Guid WarehouseId,
    string WarehouseName,
    DateOnly SettlementDate,
    string? SettlementDateBs,
    string? Reason,
    string? Narration,
    string Status,
    IReadOnlyList<StockSettlementLineDto> Lines);

public record CreateStockSettlementRequest(
    Guid WarehouseId,
    DateOnly SettlementDate,
    string? SettlementDateBs,
    string? Reason,
    string? Narration,
    IReadOnlyList<CreateStockSettlementLineRequest> Lines);

public record CreateStockSettlementLineRequest(
    Guid ProductId,
    decimal WriteOffQuantity,
    string? Reason = null);

public record NextStockSettlementNumberDto(
    string SettlementNumber,
    int Serial,
    string FiscalYear);

// ---- Stock Transfer ----

public record StockTransferLineDto(
    Guid Id,
    Guid ProductId,
    string ProductName,
    Guid UnitId,
    string UnitName,
    decimal Quantity);

public record StockTransferDto(
    Guid Id,
    string TransferNumber,
    Guid FromWarehouseId,
    string FromWarehouseName,
    Guid ToWarehouseId,
    string ToWarehouseName,
    DateOnly TransferDate,
    string? TransferDateBs,
    string? Narration,
    string Status,
    IReadOnlyList<StockTransferLineDto> Lines);

public record NextStockTransferNumberDto(
    string TransferNumber,
    int Serial,
    string FiscalYear);

public record CreateStockTransferRequest(
    Guid FromWarehouseId,
    Guid ToWarehouseId,
    DateOnly TransferDate,
    string? TransferDateBs,
    string? Narration);

public record UpdateStockTransferHeaderRequest(
    Guid FromWarehouseId,
    Guid ToWarehouseId,
    DateOnly TransferDate,
    string? TransferDateBs,
    string? Narration);

public record AddStockTransferLineRequest(
    Guid ProductId,
    Guid UnitId,
    decimal Quantity);

public record UpdateStockTransferLineRequest(
    Guid UnitId,
    decimal Quantity);

// ---- Opening Stock ----

public record OpeningStockLineDto(
    Guid Id,
    Guid ProductId,
    string ProductName,
    decimal Quantity,
    decimal UnitCost);

public record OpeningStockDto(
    Guid Id,
    string VoucherNumber,
    Guid WarehouseId,
    string WarehouseName,
    DateOnly OpeningDate,
    string? OpeningDateBs,
    string? Narration,
    string Status,
    decimal TotalValue,
    IReadOnlyList<OpeningStockLineDto> Lines);

public record CreateOpeningStockLineRequest(
    Guid ProductId,
    decimal Quantity,
    decimal UnitCost);

public record CreateOpeningStockRequest(
    Guid WarehouseId,
    DateOnly OpeningDate,
    string? OpeningDateBs,
    string? Narration,
    IReadOnlyList<CreateOpeningStockLineRequest> Lines);

public record NextOpeningStockNumberDto(
    string VoucherNumber,
    int Serial,
    string FiscalYear);

public record CarryForwardLineDto(
    Guid ProductId,
    string ProductName,
    decimal Quantity,
    decimal UnitCost);

public record CarryForwardPreviewDto(
    Guid WarehouseId,
    string WarehouseName,
    DateOnly OpeningDate,
    string PreviousFiscalYear,
    IReadOnlyList<CarryForwardLineDto> Lines);

// ---- Stock reports (read-only) ----

public record StockLedgerEntryDto(
    Guid Id,
    DateOnly MovementDate,
    Guid ProductId,
    string ProductName,
    Guid WarehouseId,
    string WarehouseName,
    decimal QuantityIn,
    decimal QuantityOut,
    decimal RunningBalance,
    string ReferenceType,
    Guid ReferenceId,
    string? ReferenceNo,
    string? PartyName,
    decimal UnitPrice,
    decimal Amount);

public record StockBalanceDto(
    Guid ProductId,
    string ProductName,
    Guid WarehouseId,
    string WarehouseName,
    decimal Balance);

public record StockSummaryBreakdownDto(string ReferenceType, decimal QuantityIn, decimal QuantityOut);

public record StockSummaryRowDto(
    Guid ProductId,
    string ProductName,
    Guid WarehouseId,
    string WarehouseName,
    decimal Opening,
    decimal StockIn,
    decimal StockOut,
    decimal Balance,
    decimal Rate,
    decimal Amount,
    IReadOnlyList<StockSummaryBreakdownDto> Breakdown);

public record ReorderSuggestionDto(
    Guid ProductId,
    string ProductName,
    decimal ReorderLevel,
    decimal CurrentBalance,
    decimal ShortBy);

// ---- Opening Stock Value (perpetual-inventory cutover) ----

/// <summary>Value of one warehouse's share of the cutover stock snapshot.</summary>
public record OpeningStockValueWarehouseDto(
    Guid WarehouseId, string WarehouseName, decimal Quantity, decimal Value);

/// <summary>Preview (and post receipt) of the ONE-TIME entry that seeds the
/// perpetual ledger: Dr Stock in Hand / Cr Capital Account for the stock the
/// business already holds when perpetual inventory starts.
///
/// <param name="Posted">Once true the button must disappear — the posting is
/// permanent and the rest of the fields describe what was posted.</param>
/// <param name="ProductCount">Distinct stocked products with a positive
/// balance; <paramref name="TotalQuantity"/> is the sum across them (mixed
/// units, shown because the screen needs it).</param></summary>
public record OpeningStockValueDto(
    DateOnly AsOfDate,
    bool Posted,
    int ProductCount,
    decimal TotalQuantity,
    decimal TotalValue,
    IReadOnlyList<OpeningStockValueWarehouseDto> Warehouses,
    DateOnly? PostedDate,
    decimal? PostedValue,
    string? JournalNumber);
