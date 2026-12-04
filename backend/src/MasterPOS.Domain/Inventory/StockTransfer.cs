using MasterPOS.Domain.Common;
using MasterPOS.Domain.Core;
using MasterPOS.Domain.Masters;

namespace MasterPOS.Domain.Inventory;

/// <summary>An inter-warehouse stock movement voucher — one document holding
/// many item lines shipped from a source warehouse to a destination one.
/// Lifecycle: Draft (sender still editing) → InTransit (sender posted; awaiting
/// the receiver's confirmation) → Completed (the receiver confirmed and the
/// ledger entries were written). Nothing moves in stock until that final
/// confirmation. A Cancelled transfer never touches stock.</summary>
public class StockTransfer : CompanyOwnedEntity
{
    public Guid BranchId { get; set; }
    public string TransferNumber { get; set; } = null!;
    public Guid FromWarehouseId { get; set; }
    public Guid ToWarehouseId { get; set; }
    public DateOnly TransferDate { get; set; }
    public string? TransferDateBs { get; set; }
    public string? Narration { get; set; }
    public StockTransferStatus Status { get; set; } = StockTransferStatus.Draft;

    /// <summary>The fiscal year this transfer was numbered under — resolved from
    /// the transfer date against the company's FiscalYears table.</summary>
    public Guid? FiscalYearId { get; set; }

    public Branch Branch { get; set; } = null!;
    public Warehouse FromWarehouse { get; set; } = null!;
    public Warehouse ToWarehouse { get; set; } = null!;
    public ICollection<StockTransferLine> Lines { get; set; } = new List<StockTransferLine>();
}