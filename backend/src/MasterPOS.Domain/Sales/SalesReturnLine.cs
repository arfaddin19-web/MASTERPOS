using MasterPOS.Domain.Common;
using MasterPOS.Domain.Masters;

namespace MasterPOS.Domain.Sales;

/// <summary>One returned bill line, snapshotted from the paid OrderLine — the
/// same VAT-inclusive unit price and line total the customer originally paid,
/// so the credit note simply reverses the bill.</summary>
public class SalesReturnLine : CompanyOwnedEntity
{
    public Guid SalesReturnId { get; set; }
    public Guid ProductId { get; set; }
    public string ProductName { get; set; } = null!;
    public decimal Quantity { get; set; }
    public decimal UnitPrice { get; set; }
    public decimal LineTotalAmount { get; set; }

    public SalesReturn SalesReturn { get; set; } = null!;
    public Product Product { get; set; } = null!;
}