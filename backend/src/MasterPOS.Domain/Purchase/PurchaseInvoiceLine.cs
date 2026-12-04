using MasterPOS.Domain.Masters;

namespace MasterPOS.Domain.Purchase;

public class PurchaseInvoiceLine
{
    public Guid Id { get; set; }

    /// <summary>Owning company (tenant key) — stamped by SaveChanges from the
    /// parent PurchaseInvoice; purchase lines are read directly by reports.</summary>
    public Guid CompanyId { get; set; }

    public Guid PurchaseInvoiceId { get; set; }
    public Guid? ProductId { get; set; }

    /// <summary>Non-null on a NonTrading line: the Expense-ledger account this
    /// line's amount is posted to (stocked trading lines go to Stock in Hand
    /// and Consumable ones to Cost of Goods Sold — see PostPurchaseJournal).
    /// Mutually exclusive with ProductId.</summary>
    public Guid? AccountId { get; set; }

    /// <summary>Free-text narration for a NonTrading expense line (e.g.
    /// "Thermal rolls - June"). Optional; falls back to the account name.</summary>
    public string? Description { get; set; }

    public Guid UnitId { get; set; }
    public decimal Quantity { get; set; }
    public decimal Rate { get; set; }

    /// <summary>Legacy per-line discount percent, kept only for historical rows
    /// written before the typed discount (below) existed.</summary>
    public decimal DiscountPercent { get; set; }

    /// <summary>Per-line discount: "Rate" (percent of the line's gross) or
    /// "Amount" (a flat rupee sum), with Value holding the figure. Reduces the
    /// line's taxable value before VAT is applied.</summary>
    public string DiscountType { get; set; } = "Rate";
    public decimal DiscountValue { get; set; }

    public decimal VatPercent { get; set; }
    public decimal LineAmount { get; set; }

    public PurchaseInvoice PurchaseInvoice { get; set; } = null!;
    public Product? Product { get; set; }
    public ChartOfAccount? Account { get; set; }
    public UnitOfMeasure Unit { get; set; } = null!;
}
