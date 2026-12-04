using MasterPOS.Domain.Common;

namespace MasterPOS.Domain.Masters;

/// <summary>
/// Barcode and KotStation/PrepTimeMinutes both exist regardless of the
/// company's BusinessType — the app shows/uses whichever set applies
/// (Trading: Barcode; Cafe: KotStation/PrepTimeMinutes). See the database
/// README for the reasoning.
/// </summary>
public class Product : CompanyOwnedEntity
{
    /// <summary>Branch this item belongs to — a branch is its own company,
    /// so branch B does not see branch A's catalogue unless the row is
    /// shared (NULL). Stamped centrally on insert by SaveChanges.</summary>
    public Guid? BranchId { get; set; }

    public Guid? CategoryId { get; set; }
    public Guid? GroupId { get; set; }
    public Guid UnitId { get; set; }
    public Guid? DefaultWarehouseId { get; set; }

    public string Name { get; set; } = null!;
    /// <summary>Short, unique-per-company product/item code. When the company
    /// has auto-generation on, it is built as {GroupCode}.{Serial} (e.g.
    /// group Food=1 → 1.1, 1.2; group Beverage=5 → 5.1, 5.5) — the serial
    /// increments per group. When auto-generation is off, the user supplies a
    /// unique code manually. See Company.AutoGenerateItemCode.</summary>
    public string ItemCode { get; set; } = null!;
    public ProductType ProductType { get; set; } = ProductType.Inventory;
    public string? Barcode { get; set; }
    public decimal PurchasePrice { get; set; }
    public decimal SalePrice { get; set; }
    public bool IsVatApplicable { get; set; } = true;
    public decimal ReorderLevel { get; set; }
    public KotStation? KotStation { get; set; }
    public int? PrepTimeMinutes { get; set; }
    public string? ImagePath { get; set; }
    /// <summary>True when this Service/Recipe item is a Recipe — a composite
    /// item built from a BOM of Inventory components. Only meaningful/product
    /// useful when ProductType == Service; Inventory/Raw/Consumable never set
    /// it.</summary>
    public bool IsRecipe { get; set; }
    public bool TrackInPos { get; set; } = true;
    public bool IsActive { get; set; } = true;

    /// <summary>Whether this item appears on the public website's menu.
    /// Default false — staff opt items in deliberately, so publishing a
    /// half-built or out-of-season item can never happen by omission. Only the
    /// website's menu query and the product form read it; the POS ignores it.
    /// Requires a positive stock balance to actually be orderable, which the
    /// site checks separately.</summary>
    public bool IsOnlineVisible { get; set; }

    /// <summary>Website-only description ("slow-cooked, serves two"). Falls
    /// back to the product name when blank, so staff are not forced to write
    /// marketing copy for every item they publish.</summary>
    public string? OnlineDescription { get; set; }
    /// <summary>POS card order — the position this item's card takes in the
    /// counter grid. Written only by the POS "Reorder" flow
    /// (<c>PUT /api/masters/products/order</c>), never by the product form.
    /// Null = never ordered: such items sort AFTER every numbered item and then
    /// by name, so a brand-new product appears at the end of the counter's
    /// layout instead of jumping into the middle of it.</summary>
    public int? SortOrder { get; set; }

    public ProductCategory? Category { get; set; }
    public ProductGroup? Group { get; set; }
    public UnitOfMeasure Unit { get; set; } = null!;
    public Warehouse? DefaultWarehouse { get; set; }

    /// <summary>This Recipe product's BOM — its list of ingredients (populated when ProductType == Recipe).</summary>
    public ICollection<ProductBom> BomComponents { get; set; } = new List<ProductBom>();

    /// <summary>The Recipe(s) this product is used as an ingredient in.</summary>
    public ICollection<ProductBom> UsedInRecipes { get; set; } = new List<ProductBom>();

    /// <summary>This product's own unit conversions — e.g. the same Carton is
    /// 12 packets for one product but 6 for another, so each product carries
    /// its own factor list against its base Unit. Factor = how many base units
    /// equal one converted unit.</summary>
    public ICollection<ProductUnitConversion> UnitConversions { get; set; } = new List<ProductUnitConversion>();
}
