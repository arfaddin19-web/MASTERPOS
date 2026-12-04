using MasterPOS.Domain.Common;
using MasterPOS.Domain.Masters;

namespace MasterPOS.Domain.Inventory;

/// <summary>One counted item on a StockAdjustment voucher. Quantities are in
/// the product's base unit. Variance = CountedQuantity − SystemQuantity (what
/// the physical count added or removed); only non-zero variances are stored.</summary>
public class StockAdjustmentLine : CompanyOwnedEntity
{
    public Guid StockAdjustmentId { get; set; }
    public Guid ProductId { get; set; }

    /// <summary>What the books said was in stock at the moment of posting.</summary>
    public decimal SystemQuantity { get; set; }

    /// <summary>What the physical count found.</summary>
    public decimal CountedQuantity { get; set; }

    public decimal Variance { get; set; }

    public StockAdjustment? StockAdjustment { get; set; }
    public Product Product { get; set; } = null!;
}