using MasterPOS.Domain.Common;
using MasterPOS.Domain.Masters;

namespace MasterPOS.Domain.Inventory;

/// <summary>One product's opening quantity and unit cost on an OpeningStock
/// voucher. Posting writes a single StockLedgerEntry
/// (ReferenceType=OpeningStock, ReferenceId=voucher) with QuantityIn = Quantity.</summary>
public class OpeningStockLine : CompanyOwnedEntity
{
    public Guid OpeningStockId { get; set; }
    public Guid ProductId { get; set; }
    public decimal Quantity { get; set; }
    public decimal UnitCost { get; set; }

    public OpeningStock? OpeningStock { get; set; }
    public Product Product { get; set; } = null!;
}