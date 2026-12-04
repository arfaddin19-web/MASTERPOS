using MasterPOS.Domain.Masters;

namespace MasterPOS.Domain.Purchase;

public class PurchaseReturnLine
{
    public Guid Id { get; set; }

    /// <summary>Owning company (tenant key) — stamped by SaveChanges from the
    /// parent PurchaseReturn.</summary>
    public Guid CompanyId { get; set; }

    public Guid PurchaseReturnId { get; set; }
    public Guid? ProductId { get; set; }

    /// <summary>Non-null on a NonTrading line: the Expense-ledger account this
    /// line's amount reverses to. Mutually exclusive with ProductId.</summary>
    public Guid? AccountId { get; set; }

    /// <summary>Free-text narration for a NonTrading expense line.</summary>
    public string? Description { get; set; }

    public Guid UnitId { get; set; }
    public decimal Quantity { get; set; }
    public decimal Rate { get; set; }

    /// <summary>Line-level discount, mirroring the purchase line: the modern
    /// contract is DiscountType ("Rate"/"Amount") + DiscountValue; DiscountPercent
    /// is kept for legacy callers.</summary>
    public decimal DiscountPercent { get; set; }
    public string DiscountType { get; set; } = "Rate";
    public decimal DiscountValue { get; set; }

    public decimal VatPercent { get; set; }
    public decimal LineAmount { get; set; }

    public PurchaseReturn PurchaseReturn { get; set; } = null!;
    public Product? Product { get; set; }
    public ChartOfAccount? Account { get; set; }
    public UnitOfMeasure Unit { get; set; } = null!;
}
