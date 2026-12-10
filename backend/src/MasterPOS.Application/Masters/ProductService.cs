using MasterPOS.Application.Common;
using MasterPOS.Domain.Common;
using MasterPOS.Domain.Masters;
using MasterPOS.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace MasterPOS.Application.Masters;

public class ProductService : IProductService
{
    private readonly MasterPosDbContext _db;
    private readonly ICurrentUserContext _currentUser;
    private readonly IAuditLogger _auditLogger;

    public ProductService(MasterPosDbContext db, ICurrentUserContext currentUser, IAuditLogger auditLogger)
    {
        _db = db;
        _currentUser = currentUser;
        _auditLogger = auditLogger;
    }

    public async Task<IReadOnlyList<ProductDto>> ListAsync(
        string? search = null, Guid? categoryId = null, ProductType? productType = null, CancellationToken ct = default)
    {
        var query = _db.Products
            .Include(p => p.Category).Include(p => p.Group).Include(p => p.Unit).Include(p => p.DefaultWarehouse)
            .Include(p => p.UnitConversions).ThenInclude(c => c.Unit)
            .Where(p => p.CompanyId == _currentUser.CompanyId && !p.IsDeleted);

        if (!string.IsNullOrWhiteSpace(search))
            query = query.Where(p => p.Name.Contains(search) || (p.ItemCode != null && p.ItemCode.Contains(search)) || (p.Barcode != null && p.Barcode.Contains(search)));
        if (categoryId is { } catId)
            query = query.Where(p => p.CategoryId == catId);
        if (productType is { } type)
            query = query.Where(p => p.ProductType == type);

        // POS card order first (see Product.SortOrder): numbered items in their
        // serial order, then everything that was never ordered — by name. That
        // second group is what EVERY list looks like before anyone presses
        // Reorder (all serials start null, so the middle key collapses to 0 for
        // every row and the name decides), which keeps the default alphabetical.
        var products = await query
            .OrderBy(p => p.SortOrder == null ? 1 : 0)
            .ThenBy(p => p.SortOrder ?? 0)
            .ThenBy(p => p.Name)
            .ToListAsync(ct);
        var transactionProductIds = await LoadTransactionProductIdsAsync(products.Select(p => p.Id), ct);
        return products.Select(p => ToDto(p, transactionProductIds.Contains(p.Id))).ToList();
    }

    public async Task<ProductDto> GetAsync(Guid id, CancellationToken ct = default)
    {
        var product = await FindOwnedAsync(id, ct);
        return ToDto(product, await HasTransactionsAsync(product.Id, ct));
    }

    public async Task<ProductDto> CreateAsync(UpsertProductRequest request, CancellationToken ct = default)
    {
        var (productType, kotStation) = ParseTypes(request);
        await ValidateReferencesAsync(request, ct);
        await ValidateBarcodeUniqueAsync(request.Barcode, existingProductId: null, ct);
        await ValidateNameUniqueAsync(request.Name, existingProductId: null, ct);

        var autoGen = await _db.Companies.Where(c => c.Id == _currentUser.CompanyId).Select(c => c.AutoGenerateItemCode).SingleAsync(ct);
        var itemCode = await ResolveItemCodeAsync(request.ItemCode, request.GroupId, autoGen, existingProductId: null, existingItemCode: null, ct);

        var product = new Product { CompanyId = _currentUser.CompanyId, ItemCode = itemCode };
        Apply(product, request, productType, kotStation, itemCode);
        _db.Products.Add(product);
        await _db.SaveChangesAsync(ct);
        await SaveUnitConversionsAsync(product, request, ct);
        await _db.SaveChangesAsync(ct);

        return ToDto(await FindOwnedAsync(product.Id, ct), hasTransactions: false);
    }

    public async Task<ProductDto> UpdateAsync(Guid id, UpsertProductRequest request, CancellationToken ct = default)
    {
        var product = await FindOwnedAsync(id, ct);
        var hasTransactions = await HasTransactionsAsync(id, ct);
        var (productType, kotStation) = ParseTypes(request);
        var autoGen = await _db.Companies.Where(c => c.Id == _currentUser.CompanyId).Select(c => c.AutoGenerateItemCode).SingleAsync(ct);

        // With transaction history only the fields a past document DEPENDS ON
        // are frozen: name, item code, group, category, unit and type. The old
        // blanket rejection blocked EVERYTHING — and because the Masters screen
        // uploads the picture and saves the recipe's BOM right after this call,
        // one frozen-field error was taking the image and BOM down with it.
        // Everything outside the list changes nothing a stored bill or stock
        // movement ever read (historical value lives in the FIFO layers since
        // the perpetual change, not in these fields), so it still saves:
        // picture, recipe BOM, prices, VAT, barcode, warehouse, POS flags.
        if (hasTransactions)
        {
            var frozen = FrozenFieldNames(product, request, productType, autoGen);
            if (frozen.Count > 0)
                throw new AppException(
                    $"{product.Name} has transaction history — {string.Join(", ", frozen)} cannot be changed. " +
                    "Bills and stock must keep meaning what they said at the time. " +
                    "Pictures, recipes, prices and POS settings can still be edited.");
        }

        await ValidateReferencesAsync(request, ct);
        await ValidateBarcodeUniqueAsync(request.Barcode, existingProductId: id, ct);
        await ValidateNameUniqueAsync(request.Name, existingProductId: id, ct);

        var itemCode = await ResolveItemCodeAsync(request.ItemCode, request.GroupId, autoGen, existingProductId: id, existingItemCode: product.ItemCode, ct);

        Apply(product, request, productType, kotStation, itemCode);
        await SaveUnitConversionsAsync(product, request, ct);
        await _db.SaveChangesAsync(ct);

        return ToDto(await FindOwnedAsync(id, ct), hasTransactions);
    }

    /// <summary>The history-frozen fields of an edit, as the labels the error
    /// message shows. An empty list means the edit touches nothing a past
    /// document depended on and may proceed even though the product has
    /// transactions. The item code is skipped when the company generates
    /// codes from the group (the payload then carries null and the code is
    /// derived — and the group itself is frozen, so it cannot drift).</summary>
    private static List<string> FrozenFieldNames(
        Product product, UpsertProductRequest request, ProductType productType, bool autoGenerateItemCode)
    {
        var frozen = new List<string>();
        if (!string.Equals(product.Name, request.Name?.Trim(), StringComparison.Ordinal)) frozen.Add("the name");
        if (product.GroupId != request.GroupId) frozen.Add("the group");
        if (product.CategoryId != request.CategoryId) frozen.Add("the category");
        if (product.UnitId != request.UnitId) frozen.Add("the unit");
        if (product.ProductType != productType) frozen.Add("the type");
        // IsRecipe is deliberately NOT frozen. No past bill, stock row or
        // valuation ever read it — it only decides whether FUTURE sales of a
        // Recipe service deduct their ingredients — so freezing it here made
        // "give this sold item a recipe" impossible: the Masters and BOM
        // screens flip the flag through this same update call, and one 409
        // took the recipe, its BOM lines and the picture down with it. The
        // ProductType check above still freezes the type itself (Service vs
        // Inventory changes what a product IS), which is the field a stored
        // document actually depends on.
        if (!autoGenerateItemCode
            && !string.Equals(product.ItemCode, request.ItemCode?.Trim(), StringComparison.OrdinalIgnoreCase))
            frozen.Add("the item code");
        return frozen;
    }

    public async Task<ProductDto> SetActiveAsync(Guid id, bool isActive, CancellationToken ct = default)
    {
        var product = await FindOwnedAsync(id, ct);
        product.IsActive = isActive;
        await _db.SaveChangesAsync(ct);
        return ToDto(product, await HasTransactionsAsync(product.Id, ct));
    }

    public async Task SetOrderAsync(IReadOnlyList<Guid> productIds, CancellationToken ct = default)
    {
        if (productIds.Count == 0)
            throw new AppException("No items were supplied to order.");
        if (productIds.Distinct().Count() != productIds.Count)
            throw new AppException("The same item appears twice in the order.");

        var ids = productIds.ToList();
        var products = await _db.Products
            .Where(p => p.CompanyId == _currentUser.CompanyId && !p.IsDeleted && ids.Contains(p.Id))
            .ToListAsync(ct);
        if (products.Count != ids.Count)
            throw new AppException("One of the items in the order no longer exists.");

        // Numbered 1..N in the sequence the caller sent. Deliberately NOT frozen
        // by the transaction-history rule: no bill, stock row or valuation ever
        // read this — it only decides where the card sits on the counter screen.
        var byId = products.ToDictionary(p => p.Id);
        for (var i = 0; i < ids.Count; i++)
            byId[ids[i]].SortOrder = i + 1;

        await _db.SaveChangesAsync(ct);
    }

    /// <summary>On-disk picture directory lives OUTSIDE the SPA's wwwroot — a deploy
    /// robocopies <c>frontend\dist</c> over wwwroot wholesale, and images are served
    /// through API endpoints (the authenticated POS one, and the public website one in
    /// <c>WebOrderIngestService</c>), so pictures must never sit in web-root.
    /// Mirrors the LicenseService precedent of app-base-directory file storage.
    /// Public so the /api/web image route builds the SAME path — one definition of
    /// where pictures live, never two.</summary>
    public static string ImageStorageRoot => Path.Combine(AppContext.BaseDirectory, "Data", "product-images");

    public async Task<ProductDto> SetImageAsync(Guid id, string fileName, string contentType, Stream content, CancellationToken ct = default)
    {
        var product = await FindOwnedAsync(id, ct);

        var ext = Path.GetExtension(fileName).ToLowerInvariant();
        if (ext is not (".jpg" or ".jpeg" or ".png" or ".webp" or ".gif"))
            throw new AppException("Picture must be a JPG, PNG, WEBP or GIF file.");
        if (!contentType.StartsWith("image/", StringComparison.OrdinalIgnoreCase))
            throw new AppException("The uploaded file is not an image.");

        var directory = Directory.CreateDirectory(ImageStorageRoot);
        var storedName = $"{product.Id:N}{ext}";
        var target = Path.Combine(directory.FullName, storedName);

        // One picture per product: retire any sibling file this product's previous
        // upload left under a different extension before writing the new one.
        foreach (var oldExt in new[] { ".jpg", ".jpeg", ".png", ".webp", ".gif" })
        {
            var oldPath = Path.Combine(directory.FullName, $"{product.Id:N}{oldExt}");
            if (!string.Equals(oldPath, target, StringComparison.OrdinalIgnoreCase) && File.Exists(oldPath))
                File.Delete(oldPath);
        }

        // Atomic-ish write: temp file then move, so a partially-written picture is
        // never served even if the request dies midway.
        var temp = target + $".{Guid.NewGuid():N}.tmp";
        await using (var fileStream = new FileStream(temp, FileMode.CreateNew, FileAccess.Write, FileShare.None, 64 * 1024, useAsync: true))
            await content.CopyToAsync(fileStream, ct);
        File.Move(temp, target, overwrite: true);

        product.ImagePath = storedName;
        await _db.SaveChangesAsync(ct);
        return ToDto(product, await HasTransactionsAsync(product.Id, ct));
    }

    public async Task<string> GetImagePathAsync(Guid id, CancellationToken ct = default)
    {
        var product = await FindOwnedAsync(id, ct);
        if (string.IsNullOrEmpty(product.ImagePath))
            throw new AppException("This product has no picture.");
        return Path.Combine(ImageStorageRoot, product.ImagePath);
    }

    public async Task<ProductDto> DeleteImageAsync(Guid id, CancellationToken ct = default)
    {
        var product = await FindOwnedAsync(id, ct);
        if (!string.IsNullOrEmpty(product.ImagePath))
        {
            var path = Path.Combine(ImageStorageRoot, product.ImagePath);
            if (File.Exists(path)) File.Delete(path);
            product.ImagePath = null;
            await _db.SaveChangesAsync(ct);
        }
        return ToDto(product, await HasTransactionsAsync(product.Id, ct));
    }

    public async Task DeleteAsync(Guid id, CancellationToken ct = default)
    {
        var product = await FindOwnedAsync(id, ct);

        if (await HasTransactionsAsync(id, ct))
            throw new AppException($"'{product.Name}' has transaction history and can't be deleted — deactivate it instead.");

        var usedInRecipes = await _db.ProductBoms
            .Where(b => b.ComponentProductId == id && !b.IsDeleted)
            .Include(b => b.FinishedProduct)
            .Select(b => b.FinishedProduct.Name)
            .Distinct()
            .ToListAsync(ct);
        if (usedInRecipes.Count > 0)
            throw new AppException($"'{product.Name}' is used as an ingredient in {string.Join(", ", usedInRecipes)} — remove it from those recipes first.");

        product.IsDeleted = true;
        await _db.SaveChangesAsync(ct);
        await _auditLogger.LogAsync("Deleted", "Masters.Products", product.Id, $"deleted product '{product.Name}'", ct);
    }

    /// <summary>
    /// True once the product appears in any real transaction — a sale, a purchase, or a
    /// stock movement of any kind. Once true the FULL edit form is locked (see
    /// <see cref="UpdateAsync"/>): bills must keep meaning what they said at the time,
    /// and stock valuation reads this row's live PurchasePrice, so even a price change
    /// would rewrite historical stock values. SetActiveAsync (deactivate/retire) is the
    /// only edit a transacted product still accepts.
    /// </summary>
    private async Task<bool> HasTransactionsAsync(Guid productId, CancellationToken ct)
        => await _db.OrderLines.AnyAsync(l => l.ProductId == productId, ct)
        || await _db.PurchaseInvoiceLines.AnyAsync(l => l.ProductId == productId, ct)
        || await _db.PurchaseReturnLines.AnyAsync(l => l.ProductId == productId, ct)
        || await _db.StockLedgerEntries.AnyAsync(l => l.ProductId == productId, ct)
        || await _db.StockAdjustmentLines.AnyAsync(l => l.ProductId == productId, ct)
        || await _db.StockTransferLines.AnyAsync(l => l.ProductId == productId, ct)
        || await _db.OpeningStockLines.AnyAsync(l => l.ProductId == productId, ct);

    public async Task<IReadOnlyList<ProductBomLineDto>> GetBomAsync(Guid productId, CancellationToken ct = default)
    {
        await GetRecipeProductAsync(productId, ct);

        return await _db.ProductBoms
            .Include(b => b.ComponentProduct).ThenInclude(p => p.Unit)
            .Where(b => b.FinishedProductId == productId && !b.IsDeleted)
            .OrderBy(b => b.ComponentProduct.Name)
            .Select(b => new ProductBomLineDto(b.ComponentProductId, b.ComponentProduct.Name, b.ComponentProduct.Unit.Name, b.Quantity))
            .ToListAsync(ct);
    }

    public async Task<IReadOnlyList<ProductBomLineDto>> SetBomAsync(Guid productId, SetProductBomRequest request, CancellationToken ct = default)
    {
        await GetRecipeProductAsync(productId, ct);

        if (request.Lines.Count == 0)
            throw new AppException("A recipe needs at least one ingredient.");
        if (request.Lines.Any(l => l.ComponentProductId == productId))
            throw new AppException("A recipe cannot use itself as an ingredient.");
        if (request.Lines.Select(l => l.ComponentProductId).Distinct().Count() != request.Lines.Count)
            throw new AppException("Each ingredient can only appear once in the recipe.");

        // Ingredients must be stocked Inventory items — never another Recipe (no sub-recipes),
        // a non-stock Service, or an internal-use-only Consumable. See Product's class remarks.
        var componentIds = request.Lines.Select(l => l.ComponentProductId).ToList();
        var components = await _db.Products
            .Where(p => p.CompanyId == _currentUser.CompanyId && !p.IsDeleted && componentIds.Contains(p.Id))
            .ToDictionaryAsync(p => p.Id, ct);

        foreach (var line in request.Lines)
        {
            if (!components.TryGetValue(line.ComponentProductId, out var component))
                throw new AppException("One of the selected ingredients no longer exists.");
            if (component.ProductType != ProductType.Inventory && component.ProductType != ProductType.Raw)
                throw new AppException($"'{component.Name}' can't be used as an ingredient — only Inventory or Raw products can be recipe components.");
            if (line.Quantity <= 0)
                throw new AppException($"Quantity for '{component.Name}' must be greater than zero.");
        }

        var existingLines = await _db.ProductBoms.Where(b => b.FinishedProductId == productId).ToListAsync(ct);
        _db.ProductBoms.RemoveRange(existingLines);
        foreach (var line in request.Lines)
        {
            _db.ProductBoms.Add(new ProductBom
            {
                FinishedProductId = productId,
                ComponentProductId = line.ComponentProductId,
                Quantity = line.Quantity,
            });
        }
        await _db.SaveChangesAsync(ct);

        return await GetBomAsync(productId, ct);
    }

    private async Task<Product> GetRecipeProductAsync(Guid productId, CancellationToken ct)
    {
        var product = await FindOwnedAsync(productId, ct);
        if (product.ProductType != ProductType.Service || !product.IsRecipe)
            throw new AppException($"'{product.Name}' isn't a Recipe service — only Service items marked as Recipes have a BOM.");
        return product;
    }

    private async Task<Product> FindOwnedAsync(Guid id, CancellationToken ct)
    {
        var product = await _db.Products
            .Include(p => p.Category).Include(p => p.Group).Include(p => p.Unit).Include(p => p.DefaultWarehouse)
            .Include(p => p.UnitConversions).ThenInclude(c => c.Unit)
            .SingleOrDefaultAsync(p => p.Id == id && p.CompanyId == _currentUser.CompanyId && !p.IsDeleted, ct);
        return product ?? throw new AppException("Product not found.");
    }

    private static (ProductType, KotStation?) ParseTypes(UpsertProductRequest request)
    {
        if (!Enum.TryParse<ProductType>(request.ProductType, ignoreCase: true, out var productType))
            throw new AppException($"Unknown product type '{request.ProductType}'.");

        KotStation? kotStation = null;
        if (!string.IsNullOrWhiteSpace(request.KotStation))
        {
            if (!Enum.TryParse<KotStation>(request.KotStation, ignoreCase: true, out var parsed))
                throw new AppException($"Unknown KOT station '{request.KotStation}'.");
            kotStation = parsed;
        }
        return (productType, kotStation);
    }

    private async Task ValidateReferencesAsync(UpsertProductRequest request, CancellationToken ct)
    {
        var companyId = _currentUser.CompanyId;

        if (!await _db.Units.AnyAsync(u => u.Id == request.UnitId && u.CompanyId == companyId && !u.IsDeleted, ct))
            throw new AppException("The selected unit does not exist.");

        if (request.CategoryId is { } categoryId
            && !await _db.ProductCategories.AnyAsync(c => c.Id == categoryId && c.CompanyId == companyId && !c.IsDeleted, ct))
            throw new AppException("The selected category does not exist.");

        if (request.GroupId is { } groupId
            && !await _db.ProductGroups.AnyAsync(g => g.Id == groupId && g.CompanyId == companyId && !g.IsDeleted, ct))
            throw new AppException("The selected group does not exist.");

        if (request.DefaultWarehouseId is { } warehouseId
            && !await _db.Warehouses.AnyAsync(w => w.Id == warehouseId && w.CompanyId == companyId && !w.IsDeleted, ct))
            throw new AppException("The selected warehouse does not exist.");
    }

    private async Task ValidateBarcodeUniqueAsync(string? barcode, Guid? existingProductId, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(barcode))
            return;

        var companyId = _currentUser.CompanyId;
        var inUse = await _db.Products.AnyAsync(
            p => p.CompanyId == companyId && !p.IsDeleted && p.Barcode == barcode && p.Id != existingProductId, ct);
        if (inUse)
            throw new AppException($"Barcode '{barcode}' is already used by another product.");
    }

    private async Task ValidateNameUniqueAsync(string? name, Guid? existingProductId, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(name))
            return;

        var companyId = _currentUser.CompanyId;
        var normalized = name.Trim();
        var inUse = await _db.Products.AnyAsync(
            p => p.CompanyId == companyId && !p.IsDeleted && p.Id != existingProductId && p.Name.Trim() == normalized, ct);
        if (inUse)
            throw new AppException($"A product named '{name.Trim()}' already exists. Give the new item a different name.");
    }

    /// <summary>Returns the product's ItemCode.
    ///
    /// When the company has <see cref="Company.AutoGenerateItemCode"/> on, the
    /// code is <b>always</b> generated — any user-supplied value is ignored:
    /// a brand-new product gets <c>{GroupCode}.{NextSerial}</c> (group code 1
    /// gives 1.1, 1.2, …; group code 5 gives 5.1, 5.5, 5.7 as products are
    /// added), and an existing product keeps its code. Generate requires the
    /// product to be in a group.
    ///
    /// When auto-generation is off, the code must be supplied manually and is
    /// validated unique across the company (case-insensitive, trimmed).
    ///
    /// On edit, a blank auto-gen-off code keeps the product's existing code.
    /// </summary>
    private async Task<string> ResolveItemCodeAsync(string? itemCode, Guid? groupId, bool autoGenerate, Guid? existingProductId, string? existingItemCode, CancellationToken ct)
    {
        var companyId = _currentUser.CompanyId;

        if (autoGenerate)
        {
            // Existing products keep their generated code forever.
            if (existingProductId is not null && existingItemCode is not null)
                return existingItemCode;

            if (groupId is not { } gid)
                throw new AppException("Item codes are auto-generated from the product group — select a group first.");

            var group = await _db.ProductGroups.SingleAsync(
                g => g.Id == gid && g.CompanyId == companyId && !g.IsDeleted, ct);

            var existing = await _db.Products
                .Where(p => p.CompanyId == companyId && !p.IsDeleted && p.GroupId == gid && p.ItemCode != null)
                .Select(p => p.ItemCode)
                .ToListAsync(ct);

            var prefix = $"{group.Code}.";
            var maxSeq = existing
                .Where(c => c.StartsWith(prefix))
                .Select(c => int.TryParse(c[prefix.Length..], out var n) ? n : 0)
                .DefaultIfEmpty(0)
                .Max();
            return $"{prefix}{maxSeq + 1}";
        }

        var code = itemCode?.Trim() ?? string.Empty;
        if (string.IsNullOrWhiteSpace(code))
        {
            // Blank on an edit keeps the product's existing (previously supplied) code.
            if (existingProductId is not null && existingItemCode is not null)
                return existingItemCode;
            throw new AppException("Provide an item code — this company has auto-generation turned off.");
        }

        var inUse = await _db.Products.AnyAsync(
            p => p.CompanyId == companyId && !p.IsDeleted
                && p.ItemCode != null && p.ItemCode.ToLower() == code.ToLower() && p.Id != existingProductId, ct);
        if (inUse)
            throw new AppException($"Item code '{code}' is already used by another product.");
        return code;
    }

    private static void Apply(Product product, UpsertProductRequest request, ProductType productType, KotStation? kotStation, string itemCode)
    {
        product.Name = request.Name;
        product.ItemCode = itemCode;
        product.ProductType = productType;
        product.CategoryId = request.CategoryId;
        product.GroupId = request.GroupId;
        product.UnitId = request.UnitId;
        product.DefaultWarehouseId = request.DefaultWarehouseId;
        product.Barcode = request.Barcode;
        product.PurchasePrice = request.PurchasePrice;
        product.SalePrice = request.SalePrice;
        product.IsVatApplicable = request.IsVatApplicable;
        product.ReorderLevel = request.ReorderLevel;
        product.KotStation = kotStation;
        product.PrepTimeMinutes = request.PrepTimeMinutes;
        product.TrackInPos = request.TrackInPos;
        product.IsActive = request.IsActive;
        product.IsRecipe = request.IsRecipe && productType == ProductType.Service;
        // Website publication is a POS-side decision (tick "show on website"
        // in the item form) and can be flipped for an item with history — it
        // changes no bill and no stock number.
        product.IsOnlineVisible = request.IsOnlineVisible;
        product.OnlineDescription = request.OnlineDescription?.Trim() ?? null;
    }

    /// <summary>Replaces a product's per-product bulk-unit conversions. Only
    /// stocked types (Inventory/Raw) can have bulk conversions; a Consumable is
    /// purchased but carries no stock, and a Service has no stock unit. Factor =
    /// how many base units equal one converted unit, and must not be 1
    /// (pointless) or a self conversion.</summary>
    private async Task SaveUnitConversionsAsync(Product product, UpsertProductRequest request, CancellationToken ct)
    {
        var conversions = request.UnitConversions ?? Array.Empty<UpsertProductUnitConversion>();
        if (conversions.Count == 0)
            return;

        if (product.ProductType != ProductType.Inventory && product.ProductType != ProductType.Raw)
            throw new AppException("Only stocked products can have bulk unit conversions.");

        if (conversions.Any(c => c.UnitId == product.UnitId))
            throw new AppException("A conversion unit cannot be the product's base unit.");

        var unitIds = conversions.Select(c => c.UnitId).Distinct().ToList();
        if (unitIds.Count != conversions.Count)
            throw new AppException("Each conversion unit can only appear once.");
        if (conversions.Any(c => c.Factor <= 0))
            throw new AppException("Every conversion factor must be greater than zero.");
        if (conversions.Any(c => c.Factor == 1m))
            throw new AppException("A conversion factor of 1 is meaningless — use the product's base unit instead.");

        var companyId = _currentUser.CompanyId;
        var validUnits = await _db.Units
            .Where(u => u.CompanyId == companyId && !u.IsDeleted && unitIds.Contains(u.Id))
            .Select(u => u.Id)
            .ToListAsync(ct);
        if (validUnits.Count != unitIds.Count)
            throw new AppException("One of the selected conversion units does not exist.");

        var existing = await _db.ProductUnitConversions
            .Where(c => c.ProductId == product.Id)
            .ToListAsync(ct);
        _db.ProductUnitConversions.RemoveRange(existing);

        foreach (var c in conversions)
        {
            _db.ProductUnitConversions.Add(new ProductUnitConversion
            {
                ProductId = product.Id,
                UnitId = c.UnitId,
                Factor = c.Factor,
            });
        }
    }

    private static ProductDto ToDto(Product p, bool hasTransactions) => new(
        p.Id, p.Name, p.ItemCode, p.ProductType.ToString(),
        p.CategoryId, p.Category?.Name,
        p.GroupId, p.Group?.Name,
        p.UnitId, p.Unit.Name,
        p.DefaultWarehouseId, p.DefaultWarehouse?.Name,
        p.Barcode, p.PurchasePrice, p.SalePrice, p.IsVatApplicable, p.ReorderLevel,
        p.KotStation?.ToString(), p.PrepTimeMinutes, p.TrackInPos, p.IsActive,
        p.IsRecipe,
        p.UnitConversions.OrderBy(c => c.Unit.Name)
            .Select(c => new ProductUnitConversionDto(c.UnitId, c.Unit.Name, c.Factor))
            .ToList(),
        hasTransactions,
        p.ImagePath,
        p.SortOrder,
        p.IsOnlineVisible,
        p.OnlineDescription);

    /// <summary>Product ids that appear in any real transaction — a sale, a
    /// purchase, or a stock movement of any kind. See <see cref="HasTransactionsAsync"/>.
    /// Runs a fixed handful of queries regardless of how many products are listed.</summary>
    private async Task<HashSet<Guid>> LoadTransactionProductIdsAsync(IEnumerable<Guid> productIds, CancellationToken ct)
    {
        var ids = productIds.ToList();
        var set = new HashSet<Guid>();
        if (ids.Count == 0) return set;
        foreach (var id in await _db.OrderLines.Where(l => ids.Contains(l.ProductId)).Select(l => l.ProductId).ToListAsync(ct)) set.Add(id);
        foreach (var id in await _db.PurchaseInvoiceLines.Where(l => l.ProductId != null && ids.Contains(l.ProductId.Value)).Select(l => l.ProductId!.Value).ToListAsync(ct)) set.Add(id);
        foreach (var id in await _db.PurchaseReturnLines.Where(l => l.ProductId != null && ids.Contains(l.ProductId.Value)).Select(l => l.ProductId!.Value).ToListAsync(ct)) set.Add(id);
        foreach (var id in await _db.StockLedgerEntries.Where(l => ids.Contains(l.ProductId)).Select(l => l.ProductId).ToListAsync(ct)) set.Add(id);
        foreach (var id in await _db.StockAdjustmentLines.Where(l => ids.Contains(l.ProductId)).Select(l => l.ProductId).ToListAsync(ct)) set.Add(id);
        foreach (var id in await _db.StockTransferLines.Where(l => ids.Contains(l.ProductId)).Select(l => l.ProductId).ToListAsync(ct)) set.Add(id);
        foreach (var id in await _db.OpeningStockLines.Where(l => ids.Contains(l.ProductId)).Select(l => l.ProductId).ToListAsync(ct)) set.Add(id);
        return set;
    }
}
