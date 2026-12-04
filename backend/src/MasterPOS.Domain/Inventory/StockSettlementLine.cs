using MasterPOS.Domain.Common;
using MasterPOS.Domain.Masters;

namespace MasterPOS.Domain.Inventory;

/// <summary>One written-off item on a StockSettlement voucher. Quantities are
/// in the product's base unit. SystemQuantity is what the books held at the
/// moment of posting; WriteOffQuantity is what was damaged/expired and removed;
/// RemainingQuantity (= SystemQuantity − WriteOffQuantity) is the stock that
/// stays on the shelf. Only lines with a positive write-off are stored.</summary>
public class StockSettlementLine : CompanyOwnedEntity
{
    public Guid StockSettlementId { get; set; }
    public Guid ProductId { get; set; }

    /// <summary>What the books said was in stock at the moment of posting.</summary>
    public decimal SystemQuantity { get; set; }

    /// <summary>How much was written off (damaged / expired / lost).</summary>
    public decimal WriteOffQuantity { get; set; }

    /// <summary>Why this line was written off (Damaged / Expired / Lost / Other).</summary>
    public string? Reason { get; set; }

    public StockSettlement? StockSettlement { get; set; }
    public Product Product { get; set; } = null!;
}
