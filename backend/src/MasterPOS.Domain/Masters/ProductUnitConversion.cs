using MasterPOS.Domain.Common;

namespace MasterPOS.Domain.Masters;

/// <summary>A unit conversion that belongs to a single product — because the
/// same physical bulk unit (e.g. a Carton) can hold a different packet count
/// per product (12 packets for one item, 6 for another), conversions must be
/// per-product, not a global unit-pair rule. Factor = how many of the
/// product's base Unit equal one converted Unit (1 Carton = 12 Packet → the
/// product converts 1 Carton into 12 base units). Scoped via Product.</summary>
public class ProductUnitConversion
{
    /// <summary>Owning company (tenant key) — stamped by SaveChanges from the
    /// parent Product, so conversion rows are tenant-scoped like the product
    /// itself (they are queried directly in unit-conversion checks).</summary>
    public Guid CompanyId { get; set; }

    public Guid ProductId { get; set; }
    public Guid UnitId { get; set; }
    public decimal Factor { get; set; }

    public Product Product { get; set; } = null!;
    public UnitOfMeasure Unit { get; set; } = null!;
}
