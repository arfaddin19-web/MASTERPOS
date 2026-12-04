using MasterPOS.Application.Common;
using MasterPOS.Domain.Masters;
using MasterPOS.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace MasterPOS.Application.Masters;

/// <summary>
/// The four "+ quick-add" lookups from the Product form (Category, Group,
/// Unit, Warehouse) — small enough that one file per module, matching
/// Infrastructure's <c>MastersConfigurations.cs</c> grouping, reads better
/// than four near-empty files.
/// </summary>
public class ProductCategoryService : IProductCategoryService
{
    private readonly MasterPosDbContext _db;
    private readonly ICurrentUserContext _currentUser;

    public ProductCategoryService(MasterPosDbContext db, ICurrentUserContext currentUser)
    {
        _db = db;
        _currentUser = currentUser;
    }

    public async Task<IReadOnlyList<ProductCategoryDto>> ListAsync(CancellationToken ct = default)
        => await _db.ProductCategories
            .Where(c => c.CompanyId == _currentUser.CompanyId && !c.IsDeleted)
            .OrderBy(c => c.Name)
            .Select(c => new ProductCategoryDto(c.Id, c.Name, c.ParentCategoryId))
            .ToListAsync(ct);

    public async Task<ProductCategoryDto> CreateAsync(CreateProductCategoryRequest request, CancellationToken ct = default)
    {
        // Deleted rows count too — IX_ProductCategories_CompanyId_Name is a
        // plain unique index, so a soft-deleted category still holds its name.
        var exists = await _db.ProductCategories.AnyAsync(
            c => c.CompanyId == _currentUser.CompanyId && c.Name == request.Name, ct);
        if (exists)
            throw new AppException($"A category named '{request.Name}' already exists.");

        var category = new ProductCategory
        {
            CompanyId = _currentUser.CompanyId,
            Name = request.Name,
            ParentCategoryId = request.ParentCategoryId,
        };
        _db.ProductCategories.Add(category);
        await _db.SaveChangesAsync(ct);
        return new ProductCategoryDto(category.Id, category.Name, category.ParentCategoryId);
    }

    public async Task<ProductCategoryDto> UpdateAsync(Guid id, UpdateProductCategoryRequest request, CancellationToken ct = default)
    {
        var category = await _db.ProductCategories
            .SingleOrDefaultAsync(c => c.Id == id && c.CompanyId == _currentUser.CompanyId && !c.IsDeleted, ct)
            ?? throw new AppException("Category not found.");

        if (request.Name != category.Name)
        {
            var duplicate = await _db.ProductCategories.AnyAsync(
                c => c.CompanyId == _currentUser.CompanyId && c.Id != id && c.Name == request.Name, ct);
            if (duplicate)
                throw new AppException($"A category named '{request.Name}' already exists.");
        }
        if (request.ParentCategoryId == id)
            throw new AppException("A category cannot be its own parent.");

        category.Name = request.Name;
        category.ParentCategoryId = request.ParentCategoryId;
        await _db.SaveChangesAsync(ct);
        return new ProductCategoryDto(category.Id, category.Name, category.ParentCategoryId);
    }

    public async Task DeleteAsync(Guid id, CancellationToken ct = default)
    {
        var category = await _db.ProductCategories
            .SingleOrDefaultAsync(c => c.Id == id && c.CompanyId == _currentUser.CompanyId && !c.IsDeleted, ct)
            ?? throw new AppException("Category not found.");

        if (await _db.ProductCategories.AnyAsync(c => c.ParentCategoryId == id && !c.IsDeleted, ct))
            throw new AppException($"'{category.Name}' has sub-categories and can't be deleted — move or delete them first.");
        if (await _db.Products.AnyAsync(p => p.CategoryId == id && p.CompanyId == _currentUser.CompanyId && !p.IsDeleted, ct))
            throw new AppException($"'{category.Name}' is used by one or more products and can't be deleted.");

        category.IsDeleted = true;
        await _db.SaveChangesAsync(ct);
    }
}

public class ProductGroupService : IProductGroupService
{
    private readonly MasterPosDbContext _db;
    private readonly ICurrentUserContext _currentUser;

    public ProductGroupService(MasterPosDbContext db, ICurrentUserContext currentUser)
    {
        _db = db;
        _currentUser = currentUser;
    }

    public async Task<IReadOnlyList<ProductGroupDto>> ListAsync(CancellationToken ct = default)
        => await _db.ProductGroups
            .Where(g => g.CompanyId == _currentUser.CompanyId && !g.IsDeleted)
            .OrderBy(g => g.Name)
            .Select(g => new ProductGroupDto(g.Id, g.Name, g.Code))
            .ToListAsync(ct);

    public async Task<ProductGroupDto> CreateAsync(CreateProductGroupRequest request, CancellationToken ct = default)
    {
        var companyId = _currentUser.CompanyId;

        // IX_ProductGroups_CompanyId_Name and _Code are PLAIN (unfiltered)
        // unique indexes, so a soft-deleted row still owns its name and its
        // number. Every duplicate check here has to look at deleted rows too:
        // filtering them out let the insert through and SQL Server answered
        // with a raw duplicate-key 500 instead of a message.
        var nameTaken = await _db.ProductGroups
            .Where(g => g.CompanyId == companyId && g.Name == request.Name)
            .Select(g => (bool?)g.IsDeleted)
            .SingleOrDefaultAsync(ct);
        if (nameTaken == false)
            throw new AppException($"A group named '{request.Name}' already exists.");
        if (nameTaken == true)
            throw new AppException($"A group named '{request.Name}' belongs to a deleted group, so that name is still taken.");

        // Numbers are never recycled: a product's item code is prefixed with its
        // group code (1.1 = group 1, product 1) and has to keep meaning the group
        // it was issued under. The Max has to cover deleted rows as well — taking
        // it over live rows only re-issued a deleted group's number and collided
        // with the index (the Code = 5 500). Deleted groups leave a gap rather
        // than handing their number to a stranger.
        var maxCode = await _db.ProductGroups
            .Where(g => g.CompanyId == companyId)
            .Select(g => (int?)g.Code)
            .MaxAsync(ct) ?? 0;

        var group = new ProductGroup { CompanyId = companyId, Name = request.Name, Code = maxCode + 1 };
        _db.ProductGroups.Add(group);
        await _db.SaveChangesAsync(ct);
        return new ProductGroupDto(group.Id, group.Name, group.Code);
    }

    public async Task<ProductGroupDto> UpdateAsync(Guid id, UpdateProductGroupRequest request, CancellationToken ct = default)
    {
        var group = await _db.ProductGroups
            .SingleOrDefaultAsync(g => g.Id == id && g.CompanyId == _currentUser.CompanyId && !g.IsDeleted, ct)
            ?? throw new AppException("Group not found.");

        if (request.Name != group.Name)
        {
            // Deleted rows count too — see CreateAsync: the unique index does.
            var duplicate = await _db.ProductGroups.AnyAsync(
                g => g.CompanyId == _currentUser.CompanyId && g.Id != id && g.Name == request.Name, ct);
            if (duplicate)
                throw new AppException($"A group named '{request.Name}' already exists.");
        }

        group.Name = request.Name;
        await _db.SaveChangesAsync(ct);
        return new ProductGroupDto(group.Id, group.Name, group.Code);
    }

    public async Task DeleteAsync(Guid id, CancellationToken ct = default)
    {
        var group = await _db.ProductGroups
            .SingleOrDefaultAsync(g => g.Id == id && g.CompanyId == _currentUser.CompanyId && !g.IsDeleted, ct)
            ?? throw new AppException("Group not found.");

        if (await _db.Products.AnyAsync(p => p.GroupId == id && p.CompanyId == _currentUser.CompanyId && !p.IsDeleted, ct))
            throw new AppException($"'{group.Name}' is used by one or more products and can't be deleted.");

        group.IsDeleted = true;
        await _db.SaveChangesAsync(ct);
    }
}

public class UnitService : IUnitService
{
    private readonly MasterPosDbContext _db;
    private readonly ICurrentUserContext _currentUser;

    public UnitService(MasterPosDbContext db, ICurrentUserContext currentUser)
    {
        _db = db;
        _currentUser = currentUser;
    }

    public async Task<IReadOnlyList<UnitDto>> ListAsync(CancellationToken ct = default)
        => await _db.Units
            .Where(u => u.CompanyId == _currentUser.CompanyId && !u.IsDeleted)
            .OrderBy(u => u.Name)
            .Select(u => new UnitDto(u.Id, u.Name, u.ShortCode))
            .ToListAsync(ct);

    public async Task<UnitDto> CreateAsync(CreateUnitRequest request, CancellationToken ct = default)
    {
        // Deleted rows count too — IX_Units_CompanyId_Name is a plain unique
        // index, so a soft-deleted unit still holds its name.
        var exists = await _db.Units.AnyAsync(
            u => u.CompanyId == _currentUser.CompanyId && u.Name == request.Name, ct);
        if (exists)
            throw new AppException($"A unit named '{request.Name}' already exists.");

        var unit = new UnitOfMeasure { CompanyId = _currentUser.CompanyId, Name = request.Name, ShortCode = request.ShortCode };
        _db.Units.Add(unit);
        await _db.SaveChangesAsync(ct);
        return new UnitDto(unit.Id, unit.Name, unit.ShortCode);
    }

    public async Task<UnitDto> UpdateAsync(Guid id, UpdateUnitRequest request, CancellationToken ct = default)
    {
        var unit = await _db.Units
            .SingleOrDefaultAsync(u => u.Id == id && u.CompanyId == _currentUser.CompanyId && !u.IsDeleted, ct)
            ?? throw new AppException("Unit not found.");

        if (request.Name != unit.Name)
        {
            var duplicate = await _db.Units.AnyAsync(
                u => u.CompanyId == _currentUser.CompanyId && u.Id != id && u.Name == request.Name, ct);
            if (duplicate)
                throw new AppException($"A unit named '{request.Name}' already exists.");
        }

        // A unit that a product with transaction history uses can't be renamed —
        // the same rewind reasoning as the product lock: past documents must keep
        // meaning exactly what they said at the time.
        if (request.Name != unit.Name)
        {
            var usedProductIds = await _db.Products
                .Where(p => p.UnitId == id && p.CompanyId == _currentUser.CompanyId && !p.IsDeleted)
                .Select(p => p.Id)
                .ToListAsync(ct);
            if (await HasTransactionProductsAsync(usedProductIds, ct))
                throw new AppException($"Unit '{unit.Name}' is used by products with transaction history, so its name can't be changed.");
        }

        unit.Name = request.Name;
        unit.ShortCode = request.ShortCode;
        await _db.SaveChangesAsync(ct);
        return new UnitDto(unit.Id, unit.Name, unit.ShortCode);
    }

    public async Task DeleteAsync(Guid id, CancellationToken ct = default)
    {
        var unit = await _db.Units
            .SingleOrDefaultAsync(u => u.Id == id && u.CompanyId == _currentUser.CompanyId && !u.IsDeleted, ct)
            ?? throw new AppException("Unit not found.");

        if (await _db.Products.AnyAsync(p => p.UnitId == id && p.CompanyId == _currentUser.CompanyId && !p.IsDeleted, ct)
            || await _db.ProductUnitConversions.AnyAsync(c => c.UnitId == id, ct))
            throw new AppException($"Unit '{unit.Name}' is in use by products or conversions and can't be deleted.");

        unit.IsDeleted = true;
        await _db.SaveChangesAsync(ct);
    }

    /// <summary>True if any of the given product ids appears in a transaction —
    /// sales or purchase lines, or a stock movement of any kind.</summary>
    private async Task<bool> HasTransactionProductsAsync(List<Guid> productIds, CancellationToken ct)
    {
        if (productIds.Count == 0) return false;
        var ids = productIds;
        if (await _db.OrderLines.AnyAsync(l => ids.Contains(l.ProductId), ct)) return true;
        if (await _db.PurchaseInvoiceLines.AnyAsync(l => l.ProductId != null && ids.Contains(l.ProductId.Value), ct)) return true;
        if (await _db.PurchaseReturnLines.AnyAsync(l => l.ProductId != null && ids.Contains(l.ProductId.Value), ct)) return true;
        if (await _db.StockLedgerEntries.AnyAsync(l => ids.Contains(l.ProductId), ct)) return true;
        if (await _db.StockAdjustmentLines.AnyAsync(l => ids.Contains(l.ProductId), ct)) return true;
        if (await _db.StockTransferLines.AnyAsync(l => ids.Contains(l.ProductId), ct)) return true;
        if (await _db.OpeningStockLines.AnyAsync(l => ids.Contains(l.ProductId), ct)) return true;
        return false;
    }
}

public class WarehouseService : IWarehouseService
{
    private readonly MasterPosDbContext _db;
    private readonly ICurrentUserContext _currentUser;

    public WarehouseService(MasterPosDbContext db, ICurrentUserContext currentUser)
    {
        _db = db;
        _currentUser = currentUser;
    }

    public async Task<IReadOnlyList<WarehouseDto>> ListAsync(CancellationToken ct = default)
    {
        // Branch = mini-company: with a branch active the picker offers THAT
        // branch's warehouses, so switching branch changes this list like it
        // changes stock and items. Warehouse.BranchId is non-nullable, so
        // there is no "shared" NULL to preserve — but a legacy row that never
        // got an owner (Guid.Empty) must stay visible rather than vanish, the
        // same "visible, never hidden" rule the master filters follow. No
        // active branch (background/anonymous, or a user with no default)
        // leaves the list untouched — single-branch installs behave as before.
        var query = _db.Warehouses
            .Where(w => w.CompanyId == _currentUser.CompanyId && !w.IsDeleted);
        if (_currentUser.BranchId is { } activeBranch)
            query = query.Where(w => w.BranchId == activeBranch || w.BranchId == Guid.Empty);

        return await query
            .OrderBy(w => w.Name)
            .Select(w => new WarehouseDto(w.Id, w.Name, w.BranchId, w.IsDefault))
            .ToListAsync(ct);
    }

    public async Task<WarehouseDto> CreateAsync(CreateWarehouseRequest request, CancellationToken ct = default)
    {
        var branchExists = await _db.Branches.AnyAsync(
            b => b.Id == request.BranchId && b.CompanyId == _currentUser.CompanyId && !b.IsDeleted, ct);
        if (!branchExists)
            throw new AppException("The selected branch does not exist.");

        var warehouse = new Warehouse
        {
            CompanyId = _currentUser.CompanyId,
            BranchId = request.BranchId,
            Name = request.Name,
            IsDefault = request.IsDefault,
        };
        _db.Warehouses.Add(warehouse);
        await _db.SaveChangesAsync(ct);
        return new WarehouseDto(warehouse.Id, warehouse.Name, warehouse.BranchId, warehouse.IsDefault);
    }

    public async Task<WarehouseDto> UpdateAsync(Guid id, UpdateWarehouseRequest request, CancellationToken ct = default)
    {
        var warehouse = await _db.Warehouses
            .SingleOrDefaultAsync(w => w.Id == id && w.CompanyId == _currentUser.CompanyId && !w.IsDeleted, ct)
            ?? throw new AppException("Warehouse not found.");

        // A warehouse with real stock history is FROZEN: once any product has
        // transacted under it (a StockLedger row keys warehouse + product
        // together), neither a rename nor a default-toggle is allowed — the
        // stock history must keep pointing at something operators and reports
        // recognise. DeleteAsync refuses in this same state, so the rule is
        // one and the same: transaction here => no edit, no delete. Before
        // the first transaction the warehouse stays freely editable.
        if (await _db.StockLedgerEntries.AnyAsync(l => l.WarehouseId == id, ct))
            throw new AppException(
                $"Warehouse '{warehouse.Name}' has stock transactions and can't be edited — " +
                "its stock history must stay intact. Create a new warehouse instead.");

        warehouse.Name = request.Name;
        warehouse.IsDefault = request.IsDefault;
        await _db.SaveChangesAsync(ct);
        return new WarehouseDto(warehouse.Id, warehouse.Name, warehouse.BranchId, warehouse.IsDefault);
    }

    public async Task DeleteAsync(Guid id, CancellationToken ct = default)
    {
        var warehouse = await _db.Warehouses
            .SingleOrDefaultAsync(w => w.Id == id && w.CompanyId == _currentUser.CompanyId && !w.IsDeleted, ct)
            ?? throw new AppException("Warehouse not found.");

        if (await _db.Products.AnyAsync(p => p.DefaultWarehouseId == id && p.CompanyId == _currentUser.CompanyId && !p.IsDeleted, ct)
            || await _db.StockLedgerEntries.AnyAsync(l => l.WarehouseId == id, ct)
            || await _db.StockAdjustments.AnyAsync(a => a.WarehouseId == id, ct)
            || await _db.StockTransfers.AnyAsync(t => t.FromWarehouseId == id || t.ToWarehouseId == id, ct)
            || await _db.OpeningStocks.AnyAsync(o => o.WarehouseId == id, ct))
            throw new AppException($"Warehouse '{warehouse.Name}' is in use by stock or orders and can't be deleted.");

        warehouse.IsDeleted = true;
        await _db.SaveChangesAsync(ct);
    }
}
