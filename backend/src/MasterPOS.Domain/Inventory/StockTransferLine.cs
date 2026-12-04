using MasterPOS.Domain.Masters;

namespace MasterPOS.Domain.Inventory;

public class StockTransferLine
{
    public Guid Id { get; set; }

    /// <summary>Owning company (tenant key) — stamped by SaveChanges from the
    /// parent StockTransfer.</summary>
    public Guid CompanyId { get; set; }

    public Guid StockTransferId { get; set; }
    public Guid ProductId { get; set; }
    public Guid UnitId { get; set; }
    public decimal Quantity { get; set; }

    public StockTransfer StockTransfer { get; set; } = null!;
    public Product Product { get; set; } = null!;
    public UnitOfMeasure Unit { get; set; } = null!;
}