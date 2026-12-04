using MasterPOS.Domain.Common;
using MasterPOS.Domain.Core;
using MasterPOS.Domain.Masters;

namespace MasterPOS.Domain.Inventory;

/// <summary>Human-readable string-equivalent of StockReferenceType.Adjustment.</summary>
public enum StockAdjustmentStatus { Posted }

/// <summary>A stock-count/adjustment voucher for one warehouse. You either
/// take a full count-sheet or pick specific products, type what's actually
/// on the shelves, and posting writes one StockLedgerEntry
/// (ReferenceType=Adjustment) per differing item — a positive variance adds
/// stock, a negative one writes it off. Save *is* the posting step: there is
/// no Draft.</summary>
public class StockAdjustment : CompanyOwnedEntity
{
    public Guid BranchId { get; set; }
    public string AdjustmentNumber { get; set; } = null!;
    public Guid WarehouseId { get; set; }
    public DateOnly AdjustmentDate { get; set; }
    public string? AdjustmentDateBs { get; set; }
    public string? Narration { get; set; }
    public StockAdjustmentStatus Status { get; set; } = StockAdjustmentStatus.Posted;

    /// <summary>The fiscal year this adjustment was numbered under — resolved
    /// from the adjustment date against the company's FiscalYears table.</summary>
    public Guid? FiscalYearId { get; set; }

    public Branch Branch { get; set; } = null!;
    public Warehouse Warehouse { get; set; } = null!;
    public ICollection<StockAdjustmentLine> Lines { get; set; } = new List<StockAdjustmentLine>();
}