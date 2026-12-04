using MasterPOS.Domain.Common;
using MasterPOS.Domain.Masters;

namespace MasterPOS.Domain.Inventory;

/// <summary>An opening-stock voucher for one warehouse. Manual entries are
/// created *and* posted in one call (stamping an "OS-" number and writing an
/// OpeningStock ledger entry per line); the "carry previous fiscal year
/// closing stock" flow creates the same voucher as a Draft so it can be
/// reviewed and edited before Post. A product/warehouse can only be opened
/// once per fiscal year — later years are brought in via carry-forward.</summary>
public class OpeningStock : CompanyOwnedEntity
{
    public string VoucherNumber { get; set; } = null!;
    public Guid WarehouseId { get; set; }
    public DateOnly OpeningDate { get; set; }
    public string? OpeningDateBs { get; set; }
    public string? Narration { get; set; }
    public OpeningStockStatus Status { get; set; } = OpeningStockStatus.Posted;

    /// <summary>The fiscal year this opening voucher was numbered under —
    /// resolved from the opening date against the company's FiscalYears table.</summary>
    public Guid? FiscalYearId { get; set; }

    public Warehouse Warehouse { get; set; } = null!;
    public ICollection<OpeningStockLine> Lines { get; set; } = new List<OpeningStockLine>();
}