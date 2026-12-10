namespace MasterPOS.Application.Masters;

public record ProductUnitConversionDto(Guid UnitId, string UnitName, decimal Factor);

public record ProductDto(
    Guid Id,
    string Name,
    string ItemCode,
    string ProductType,
    Guid? CategoryId,
    string? CategoryName,
    Guid? GroupId,
    string? GroupName,
    Guid UnitId,
    string UnitName,
    Guid? DefaultWarehouseId,
    string? DefaultWarehouseName,
    string? Barcode,
    decimal PurchasePrice,
    decimal SalePrice,
    bool IsVatApplicable,
    decimal ReorderLevel,
    string? KotStation,
    int? PrepTimeMinutes,
    bool TrackInPos,
    bool IsActive,
    bool IsRecipe,
    IReadOnlyList<ProductUnitConversionDto> UnitConversions,
    bool HasTransactions,
    string? ImagePath = null,
    int? SortOrder = null,
    /// <summary>Published to the shop's website menu (read by GET /api/web/menu).</summary>
    bool IsOnlineVisible = false,
    /// <summary>Site-only description; null = the site falls back to nothing.</summary>
    string? OnlineDescription = null);

/// <param name="ProductType">Enum member name: "Inventory", "Service", "Consumable" or "Raw".</param>
/// <param name="ItemCode">Unique-per-company product code; auto-generated as
/// {group code}.{next serial} (e.g. 1.5) when Company.AutoGenerateItemCode is on,
/// or supplied manually when it's off.</param>
/// <param name="KotStation">Enum member name "Kitchen"/"Bar", or null.</param>
/// <param name="IsRecipe">True only for Service items that are Recipes (carry a BOM).</param>
/// <param name="UnitConversions">Per-product bulk-unit conversions — how many base units equal one converted unit.</param>
public record UpsertProductRequest(
    string Name,
    string? ItemCode,
    string ProductType,
    Guid? CategoryId,
    Guid? GroupId,
    Guid UnitId,
    Guid? DefaultWarehouseId,
    string? Barcode,
    decimal PurchasePrice,
    decimal SalePrice,
    bool IsVatApplicable,
    decimal ReorderLevel,
    string? KotStation,
    int? PrepTimeMinutes,
    bool TrackInPos,
    bool IsActive,
    bool IsRecipe,
    IReadOnlyList<UpsertProductUnitConversion> UnitConversions,
    /// <summary>Publish to the website menu. Off by default: an item only
    /// reaches the public site when somebody ticks it, and
    /// GET /api/web/menu refuses anything not marked here.</summary>
    bool IsOnlineVisible = false,
    string? OnlineDescription = null);

public record UpsertProductUnitConversion(Guid UnitId, decimal Factor);

public record SetProductActiveRequest(bool IsActive);

/// <summary>The POS grid's new display order — the product ids in the order the
/// cards should appear. The server numbers them 1..N in that sequence; items
/// not listed keep whatever they had (null = end of the list, then by name —
/// see <c>Product.SortOrder</c>).</summary>
public record SetProductOrderRequest(IReadOnlyList<Guid> ProductIds);

public record ProductBomLineDto(Guid ComponentProductId, string ComponentProductName, string UnitName, decimal Quantity);

public record SetProductBomLine(Guid ComponentProductId, decimal Quantity);

public record SetProductBomRequest(IReadOnlyList<SetProductBomLine> Lines);
