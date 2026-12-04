using MasterPOS.Domain.Common;
using MasterPOS.Domain.Masters;

namespace MasterPOS.Domain.Inventory;

/// <summary>One FIFO receipt: units that arrived together at one cost, plus
/// whatever is left unconsumed of them.
///
/// This is the value backing the Stock in Hand ledger — the stock value of a
/// product/warehouse is <c>SUM(QuantityRemaining × UnitCost)</c>, and every
/// outbound movement (a sale closing, a purchase return, a shrinkage count)
/// burns the OLDEST layer first. Inbound movements append a new layer
/// (purchase, a sales return coming back, the one-time perpetual cutover
/// seed).
///
/// Append-only like <see cref="StockLedgerEntry"/>: the only field that ever
/// changes after insert is QuantityRemaining, and only downwards. It exists
/// separately from the quantity ledger because the quantity ledger must stay
/// true even when a movement carries no value (pre-cutover opening stock),
/// while this one answers a different question: what is that stock WORTH.
/// The two agree exactly once the perpetual cutover entry has been posted,
/// which is what makes "Stock in Hand balance == Σ layers" a checkable
/// invariant instead of a hope.</summary>
public class StockValueLayer
{
    public Guid Id { get; set; }
    public Guid CompanyId { get; set; }
    public Guid WarehouseId { get; set; }
    public Guid ProductId { get; set; }

    /// <summary>Units this receipt originally brought in.</summary>
    public decimal Quantity { get; set; }

    /// <summary>What is left of them. Drives FIFO: consumption reads layers
    /// ordered oldest-first and works QuantityRemaining down.</summary>
    public decimal QuantityRemaining { get; set; }

    /// <summary>Cost per base unit at receipt.</summary>
    public decimal UnitCost { get; set; }

    /// <summary>Why this layer exists: 'PurchaseInvoice' (a receipt),
    /// 'OpeningValue' (the perpetual cutover seed), 'SalesReturn' (units
    /// coming back at the rate they were sold at).</summary>
    public string ReferenceType { get; set; } = null!;
    public Guid ReferenceId { get; set; }

    public DateTime CreatedAtUtc { get; set; } = DateTime.UtcNow;
    public Guid? CreatedByUserId { get; set; }

    public Warehouse Warehouse { get; set; } = null!;
    public Product Product { get; set; } = null!;
}
