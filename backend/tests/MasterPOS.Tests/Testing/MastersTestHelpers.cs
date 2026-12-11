using System.Net;
using System.Net.Http;
using MasterPOS.Application.Inventory;
using MasterPOS.Application.Masters;

namespace MasterPOS.Tests.Testing;

/// <summary>Small, reused-everywhere setup steps (a unit, a category, a
/// warehouse, a plain product) that most test classes need before they can
/// exercise the business rule they're actually about — factored out so
/// e.g. every Sales/Purchase/Inventory test isn't re-deriving "how do I get
/// a sellable product" from scratch.</summary>
public static class MastersTestHelpers
{
    public static async Task<UnitDto> CreateUnitAsync(HttpClient client, string name = "Kilogram", string? shortCode = "kg")
    {
        var response = await client.PostJsonAsync("/api/masters/units", new CreateUnitRequest(ApiTestFixture.Unique(name), shortCode));
        return await response.ReadAsAsync<UnitDto>();
    }

    public static async Task<ProductCategoryDto> CreateCategoryAsync(HttpClient client, string name = "Groceries")
    {
        var response = await client.PostJsonAsync("/api/masters/categories", new CreateProductCategoryRequest(ApiTestFixture.Unique(name), null));
        return await response.ReadAsAsync<ProductCategoryDto>();
    }

    public static async Task<WarehouseDto> CreateWarehouseAsync(HttpClient client, Guid branchId, string name = "Store", bool isDefault = false)
    {
        var response = await client.PostJsonAsync("/api/masters/warehouses", new CreateWarehouseRequest(ApiTestFixture.Unique(name), branchId, isDefault));
        return await response.ReadAsAsync<WarehouseDto>();
    }

    public static async Task<ProductDto> CreateProductAsync(
        HttpClient client,
        Guid unitId,
        string name = "Product",
        string productType = "Inventory",
        Guid? categoryId = null,
        Guid? defaultWarehouseId = null,
        decimal purchasePrice = 100m,
        decimal salePrice = 150m,
        bool isVatApplicable = true,
        decimal reorderLevel = 0m,
        bool trackInPos = true,
        bool isOnlineVisible = false,
        string? onlineDescription = null)
    {
        // The backend has no ProductType "Recipe" — a Recipe is a Service-typed
        // product flagged IsRecipe:true (with a BOM). Tests that ask for a
        // "Recipe" get that real contract so the products endpoint accepts them.
        var backendProductType = productType == "Recipe" ? "Service" : productType;
        var response = await client.PostJsonAsync("/api/masters/products", new UpsertProductRequest(
            Name: ApiTestFixture.Unique(name),
            ItemCode: ApiTestFixture.Unique("I"),
            ProductType: backendProductType,
            CategoryId: categoryId,
            GroupId: null,
            UnitId: unitId,
            DefaultWarehouseId: defaultWarehouseId,
            Barcode: null,
            PurchasePrice: purchasePrice,
            SalePrice: salePrice,
            IsVatApplicable: isVatApplicable,
            ReorderLevel: reorderLevel,
            KotStation: null,
            PrepTimeMinutes: null,
            TrackInPos: trackInPos,
            IsActive: true,
            IsRecipe: productType == "Recipe",
            UnitConversions: Array.Empty<UpsertProductUnitConversion>(),
            IsOnlineVisible: isOnlineVisible,
            OnlineDescription: onlineDescription));
        return await response.ReadAsAsync<ProductDto>();
    }

    public static async Task<PartyDto> CreatePartyAsync(HttpClient client, string partyType = "Supplier", string name = "Party")
    {
        var response = await client.PostJsonAsync("/api/masters/parties", new UpsertPartyRequest(
            PartyType: partyType,
            Name: ApiTestFixture.Unique(name),
            Phone: null,
            Email: null,
            Address: null,
            VatOrPanNumber: null,
            OpeningBalanceAmount: 0,
            OpeningBalanceType: "Dr",
            CreditLimit: null,
            IsMember: null,
            Grade: null));
        return await response.ReadAsAsync<PartyDto>();
    }

    /// <summary>A published product that is actually IN STOCK. Without a
    /// ledger row a company that forbids negative stock reads as sold out —
    /// which the website now shows (and refuses to sell), exactly as
    /// close-bill would. Returns the product so callers can assert on it.</summary>
    public static async Task<ProductDto> CreateStockedProductAsync(
        HttpClient client,
        Guid branchId,
        decimal salePrice = 150m,
        string name = "Web Item",
        bool isOnlineVisible = false,
        string? onlineDescription = null)
    {
        var unit = await CreateUnitAsync(client);
        var warehouse = await CreateWarehouseAsync(client, branchId, "Web Stock Store");
        var product = await CreateProductAsync(
            client, unit.Id, name, salePrice: salePrice,
            defaultWarehouseId: warehouse.Id,
            isOnlineVisible: isOnlineVisible, onlineDescription: onlineDescription);

        var response = await client.PostJsonAsync("/api/inventory/opening-stock",
            new CreateOpeningStockRequest(
                warehouse.Id,
                DateOnly.FromDateTime(DateTime.UtcNow),
                null,
                null,
                [new CreateOpeningStockLineRequest(product.Id, 100m, 10m)]));
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);

        return product;
    }
}
