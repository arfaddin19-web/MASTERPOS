using MasterPOS.Domain.Common;
using MasterPOS.Domain.Core;
using MasterPOS.Domain.Masters;

namespace MasterPOS.Domain.Inventory;

/// <summary>A settlement is always posted on save — there is no draft state.</summary>
public enum StockSettlementStatus { Posted }

/// <summary>A damaged/expired/lost stock write-off voucher for one warehouse.
/// The operator picks the affected products, types how much has to come out of
/// stock (the write-off quantity) and a reason, and posting writes one
/// StockLedgerEntry (ReferenceType=Settlement, QuantityOut=write-off) per line.
/// Save *is* the posting step — there is no Draft; a mistake is corrected with
/// a fresh settlement.</summary>
public class StockSettlement : CompanyOwnedEntity
{
    public Guid BranchId { get; set; }
    public string SettlementNumber { get; set; } = null!;
    public Guid WarehouseId { get; set; }
    public DateOnly SettlementDate { get; set; }
    public string? SettlementDateBs { get; set; }

    /// <summary>Why the stock is being written off — Damaged, Expired, Lost,
    /// Other (free text is allowed).</summary>
    public string? Reason { get; set; }
    public string? Narration { get; set; }
    public StockSettlementStatus Status { get; set; } = StockSettlementStatus.Posted;

    /// <summary>The fiscal year this settlement was numbered under — resolved
    /// from the settlement date against the company's FiscalYears table.</summary>
    public Guid? FiscalYearId { get; set; }

    public Branch Branch { get; set; } = null!;
    public Warehouse Warehouse { get; set; } = null!;
    public ICollection<StockSettlementLine> Lines { get; set; } = new List<StockSettlementLine>();
}
