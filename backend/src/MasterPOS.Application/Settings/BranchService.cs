using MasterPOS.Application.Common;
using MasterPOS.Domain.Core;
using MasterPOS.Domain.Masters;
using MasterPOS.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace MasterPOS.Application.Settings;

/// <summary>Branches — one business, several locations.
///
/// A branch is the scope everything operational is stamped with: orders,
/// journal entries, tables, printers, payroll and warehouses all carry a
/// BranchId, and the header-driven <c>X-Branch-Id</c> (Slice 2) decides which
/// one the signed-in user is working in.
///
/// Two rules make this safe rather than fancy:
/// <list type="bullet">
/// <item>The PRIMARY branch — the one setup created — can be renamed but never
/// deleted or deactivated: every row that predates a second branch is stamped
/// with it, so removing it would strand the whole history.</item>
/// <item>A branch WITH data can only be deactivated, never deleted. Retiring a
/// location is a normal event; erasing its books is not.</item>
/// </list>
/// Deactivation is also refused while it is the only active branch.</summary>
public interface IBranchService
{
    Task<IReadOnlyList<BranchDto>> ListAsync(CancellationToken ct = default);
    Task<BranchDto> CreateAsync(CreateBranchRequest request, CancellationToken ct = default);
    Task<BranchDto> UpdateAsync(Guid id, UpdateBranchRequest request, CancellationToken ct = default);
    Task DeleteAsync(Guid id, CancellationToken ct = default);

    /// <summary>Copy the primary branch's items, parties and ledgers into an
    /// EXISTING branch — the "I created it empty / I unticked the box by
    /// mistake" remedy. Idempotent: anything the branch already has (matched by
    /// item code, party name and ledger name) is skipped, so pressing it twice
    /// never duplicates a catalogue or trips the branch-scoped unique indexes.</summary>
    Task<string> FillCatalogueAsync(Guid branchId, CancellationToken ct = default);
}

public class BranchService : IBranchService
{
    private readonly MasterPosDbContext _db;
    private readonly ICurrentUserContext _currentUser;
    private readonly IAuditLogger _auditLogger;

    public BranchService(MasterPosDbContext db, ICurrentUserContext currentUser, IAuditLogger auditLogger)
    {
        _db = db;
        _currentUser = currentUser;
        _auditLogger = auditLogger;
    }

    public async Task<IReadOnlyList<BranchDto>> ListAsync(CancellationToken ct = default)
        => await _db.Branches
            .Where(b => b.CompanyId == _currentUser.CompanyId && !b.IsDeleted)
            .OrderByDescending(b => b.IsPrimary).ThenBy(b => b.Name)
            .Select(b => new BranchDto(b.Id, b.Name, b.City, b.Address, b.Phone, b.IsPrimary, b.IsActive))
            .ToListAsync(ct);

    public async Task<BranchDto> CreateAsync(CreateBranchRequest request, CancellationToken ct = default)
    {
        var name = request.Name?.Trim() ?? string.Empty;
        if (name.Length == 0) throw new AppException("Branch name is required.");
        if (name.Length > 100) throw new AppException("Branch name must be 100 characters or fewer.");
        if (await _db.Branches.AnyAsync(b => b.CompanyId == _currentUser.CompanyId && !b.IsDeleted
                                              && b.Name.ToLower() == name.ToLower(), ct))
            throw new AppException($"A branch named '{name}' already exists.");

        // First branch ever = primary (defensive: setup normally sets this,
        // but a company whose branch list is empty must not end up with none
        // that can be deleted).
        var hasAny = await _db.Branches.AnyAsync(b => b.CompanyId == _currentUser.CompanyId, ct);

        var branch = new Branch
        {
            CompanyId = _currentUser.CompanyId,
            Name = name,
            City = request.City?.Trim(),
            Address = request.Address?.Trim(),
            Phone = request.Phone?.Trim(),
            IsActive = true,
            IsPrimary = !hasAny,
        };
        _db.Branches.Add(branch);
        await _db.SaveChangesAsync(ct);

        // Clone the primary's catalogue so the new location is usable the
        // moment it exists — an empty branch cannot sell anything.
        var copied = hasAny && request.CopyCatalogue
            ? await CloneCatalogueAsync(branch, ct)
            : "nothing to copy (fresh branch)";

        await _auditLogger.LogAsync("Created", "Core.Branches", branch.Id,
            $"created branch {branch.Name} — {copied}", ct);

        return new BranchDto(branch.Id, branch.Name, branch.City, branch.Address, branch.Phone, branch.IsPrimary, branch.IsActive);
    }

    /// <summary>Copy the source branch's catalogue into a new one: a warehouse
    /// to receive stock into (a branch without one cannot post a purchase or
    /// an opening-stock voucher at all), then items — with their unit
    /// conversions and recipe BOMs — parties, and the whole chart of
    /// accounts.
    ///
    /// Three deliberate choices: the product's DEFAULT WAREHOUSE is re-pointed
    /// at the new branch's warehouse (the old one belongs to the source and
    /// would route sales into another location's stock); a party's opening
    /// balance and loyalty points are NOT copied (a new branch starts owing
    /// nothing and holding nobody's points — copying them would invent both
    /// in the new branch's books); and image paths are shared because the
    /// picture file itself is company-level storage.</summary>
    private async Task<string> CloneCatalogueAsync(Branch target, CancellationToken ct)
    {
        var companyId = target.CompanyId;
        var source = await _db.Branches
            .Where(b => b.CompanyId == companyId && !b.IsDeleted && b.Id != target.Id)
            .OrderByDescending(b => b.IsPrimary)
            .ThenBy(b => b.CreatedAtUtc)
            .FirstOrDefaultAsync(ct);
        if (source is null) return "no source branch";

        // 1. Somewhere for the stock to live.
        var warehouse = await _db.Warehouses
            .FirstOrDefaultAsync(w => w.BranchId == target.Id && !w.IsDeleted, ct);
        if (warehouse is null)
        {
            warehouse = new Warehouse
            {
                CompanyId = companyId,
                BranchId = target.Id,
                Name = target.Name,
                IsDefault = true,
            };
            _db.Warehouses.Add(warehouse);
            await _db.SaveChangesAsync(ct);
        }

        var products = await CloneProductsAsync(source.Id, target.Id, warehouse.Id, Array.Empty<string>(), ct);
        var parties = await ClonePartiesAsync(source.Id, target.Id, Array.Empty<string>(), ct);
        var accounts = await CloneAccountsAsync(source.Id, target.Id, Array.Empty<string>(), ct);
        return $"{products} items, {parties} parties, {accounts} ledgers, warehouse '{warehouse.Name}'";
    }

    public async Task<string> FillCatalogueAsync(Guid branchId, CancellationToken ct = default)
    {
        var target = await FindAsync(branchId, ct);

        // The primary branch IS the source — nothing to fill.
        if (target.IsPrimary)
            throw new AppException("The primary branch already holds the catalogue.");

        // Everything the branch already has, so a second press is a no-op
        // instead of a duplicate catalogue (and instead of tripping the
        // branch-scoped unique indexes on item code).
        //
        // IgnoreQueryFilters is REQUIRED here, not an optimisation: these
        // reads target a branch that is almost certainly NOT the one the
        // caller has active, and the global branch filter would hide its rows
        // — the skip set would come back empty and the "idempotent" fill would
        // insert duplicates (caught live: 500 on IX_Products_..._ItemCode).
        // The CompanyId predicate stays explicit because IgnoreQueryFilters
        // drops the tenant filter too.
        var heldProducts = await _db.Products
            .IgnoreQueryFilters()
            .Where(p => p.CompanyId == _currentUser.CompanyId && p.BranchId == target.Id && !p.IsDeleted)
            .Select(p => p.ItemCode ?? p.Name)
            .ToListAsync(ct);
        var heldParties = await _db.Parties
            .IgnoreQueryFilters()
            .Where(p => p.CompanyId == _currentUser.CompanyId && p.BranchId == target.Id && !p.IsDeleted)
            .Select(p => p.Name)
            .ToListAsync(ct);
        var heldAccounts = await _db.ChartOfAccounts
            .IgnoreQueryFilters()
            .Where(a => a.CompanyId == _currentUser.CompanyId && a.BranchId == target.Id && !a.IsDeleted)
            .Select(a => a.Name)
            .ToListAsync(ct);

        // Same warehouse rule as creation: a branch with no warehouse cannot
        // receive stock at all, so make one first.
        var warehouse = await _db.Warehouses
            .FirstOrDefaultAsync(w => w.BranchId == target.Id && !w.IsDeleted, ct);
        if (warehouse is null)
        {
            warehouse = new Warehouse
            {
                CompanyId = target.CompanyId,
                BranchId = target.Id,
                Name = target.Name,
                IsDefault = true,
            };
            _db.Warehouses.Add(warehouse);
            await _db.SaveChangesAsync(ct);
        }

        var source = await _db.Branches
            .Where(b => b.CompanyId == target.CompanyId && !b.IsDeleted && b.Id != target.Id)
            .OrderByDescending(b => b.IsPrimary)
            .ThenBy(b => b.CreatedAtUtc)
            .FirstOrDefaultAsync(ct);
        if (source is null) throw new AppException("No source branch to copy from.");

        var products = await CloneProductsAsync(source.Id, target.Id, warehouse.Id, heldProducts, ct);
        var parties = await ClonePartiesAsync(source.Id, target.Id, heldParties, ct);
        var accounts = await CloneAccountsAsync(source.Id, target.Id, heldAccounts, ct);

        var summary = $"filled branch {target.Name} — {products} items, {parties} parties, {accounts} ledgers added";
        await _auditLogger.LogAsync("Updated", "Core.Branches", target.Id, summary, ct);
        return summary;
    }

    /// <param name="existingKeys">Keys (item code, party/ledger name) the target
    /// branch ALREADY has — passed only by <see cref="FillCatalogueAsync"/> so a
    /// re-fill skips them instead of duplicating or tripping a unique index.</param>
    private async Task<int> CloneProductsAsync(Guid sourceBranchId, Guid targetBranchId, Guid targetWarehouseId,
        IReadOnlyCollection<string> existingKeys, CancellationToken ct)
    {
        var allProducts = await _db.Products
            .IgnoreQueryFilters()   // cross-branch by design — see FillCatalogueAsync
            .Where(p => p.CompanyId == _currentUser.CompanyId && p.BranchId == sourceBranchId && !p.IsDeleted)
            .ToListAsync(ct);
        var products = existingKeys.Count > 0
            ? allProducts.Where(p => !existingKeys.Contains(p.ItemCode ?? p.Name)).ToList()
            : allProducts;
        if (products.Count == 0) return 0;

        var idMap = new Dictionary<Guid, Guid>();
        // Target rows that already exist, keyed by item code — a skipped
        // component must still resolve (to the row already there) so a recipe
        // keeps its full ingredient list instead of losing those lines.
        var existingByKey = new Dictionary<string, Guid>(StringComparer.OrdinalIgnoreCase);
        foreach (var held in await _db.Products
            .IgnoreQueryFilters()   // target branch, which the caller is not on
            .Where(p => p.CompanyId == _currentUser.CompanyId && p.BranchId == targetBranchId && !p.IsDeleted)
            .ToListAsync(ct))
        {
            var key = held.ItemCode ?? held.Name;
            if (!existingByKey.ContainsKey(key)) existingByKey[key] = held.Id;
        }

        foreach (var source in products)
        {
            var clone = new Product
            {
                Id = Guid.NewGuid(),
                CompanyId = source.CompanyId,
                BranchId = targetBranchId,
                CategoryId = source.CategoryId,   // categories/groups/units are business-level, shared
                GroupId = source.GroupId,
                UnitId = source.UnitId,
                DefaultWarehouseId = targetWarehouseId,
                Name = source.Name,
                ItemCode = source.ItemCode,
                ProductType = source.ProductType,
                Barcode = source.Barcode,
                PurchasePrice = source.PurchasePrice,
                SalePrice = source.SalePrice,
                IsVatApplicable = source.IsVatApplicable,
                ReorderLevel = source.ReorderLevel,
                KotStation = source.KotStation,
                PrepTimeMinutes = source.PrepTimeMinutes,
                ImagePath = source.ImagePath,
                IsRecipe = source.IsRecipe,
                TrackInPos = source.TrackInPos,
                IsActive = source.IsActive,
                SortOrder = source.SortOrder,
            };
            _db.Products.Add(clone);
            idMap[source.Id] = clone.Id;
        }
        await _db.SaveChangesAsync(ct);

        // Unit conversions belong to the product they convert (a Carton is
        // 12 of one item and 6 of another), so they travel with it.
        var conversions = await _db.ProductUnitConversions
            .Where(c => products.Select(p => p.Id).Contains(c.ProductId))
            .ToListAsync(ct);
        foreach (var conversion in conversions)
        {
            _db.ProductUnitConversions.Add(new ProductUnitConversion
            {
                CompanyId = conversion.CompanyId,
                ProductId = idMap[conversion.ProductId],
                UnitId = conversion.UnitId,
                Factor = conversion.Factor,
            });
        }

        // Recipe BOMs: components are cloned too, so both ends of every line
        // are remapped — a recipe without ingredients cannot be sold. A
        // component that was SKIPPED (the branch already has it) resolves to
        // the row already there rather than dropping the line.
        var productIds = products.Select(p => p.Id).ToList();
        var boms = await _db.ProductBoms
            .Where(b => b.CompanyId == _currentUser.CompanyId && !b.IsDeleted && productIds.Contains(b.FinishedProductId))
            .ToListAsync(ct);
        foreach (var bom in boms)
        {
            var componentId = idMap.TryGetValue(bom.ComponentProductId, out var mapped)
                ? mapped
                : ResolveExisting(bom.ComponentProductId);
            if (componentId is null) continue;
            _db.ProductBoms.Add(new ProductBom
            {
                Id = Guid.NewGuid(),
                CompanyId = bom.CompanyId,
                FinishedProductId = idMap[bom.FinishedProductId],
                ComponentProductId = componentId.Value,
                Quantity = bom.Quantity,
            });
        }

        await _db.SaveChangesAsync(ct);
        return products.Count;

        // A source component that made it into neither idMap nor the copy
        // batch: fall back to the target's own row with the same item code.
        Guid? ResolveExisting(Guid sourceProductId)
        {
            var sourceRow = allProducts.FirstOrDefault(p => p.Id == sourceProductId);
            if (sourceRow is null) return null;
            return existingByKey.TryGetValue(sourceRow.ItemCode ?? sourceRow.Name, out var held) ? held : null;
        }
    }

    private async Task<int> ClonePartiesAsync(Guid sourceBranchId, Guid targetBranchId,
        IReadOnlyCollection<string> existingKeys, CancellationToken ct)
    {
        var parties = await _db.Parties
            .IgnoreQueryFilters()   // cross-branch by design — see FillCatalogueAsync
            .Where(p => p.CompanyId == _currentUser.CompanyId && p.BranchId == sourceBranchId && !p.IsDeleted)
            .ToListAsync(ct);
        if (existingKeys.Count > 0)
            parties = parties.Where(p => !existingKeys.Contains(p.Name)).ToList();
        if (parties.Count == 0) return 0;

        foreach (var source in parties)
        {
            _db.Parties.Add(new Party
            {
                Id = Guid.NewGuid(),
                CompanyId = source.CompanyId,
                BranchId = targetBranchId,
                PartyType = source.PartyType,
                Name = source.Name,
                Phone = source.Phone,
                Email = source.Email,
                Address = source.Address,
                VatOrPanNumber = source.VatOrPanNumber,
                // No opening balance and no loyalty points: a new branch
                // starts owing nothing and holding nobody's points. Copying
                // them would invent both in the new branch's books.
                OpeningBalanceAmount = 0m,
                CreditLimit = source.CreditLimit,
                IsMember = source.IsMember,
                Grade = source.Grade,
                LoyaltyPoints = 0m,
                IsActive = source.IsActive,
            });
        }
        await _db.SaveChangesAsync(ct);
        return parties.Count;
    }

    private async Task<int> CloneAccountsAsync(Guid sourceBranchId, Guid targetBranchId,
        IReadOnlyCollection<string> existingKeys, CancellationToken ct)
    {
        var allAccounts = await _db.ChartOfAccounts
            .IgnoreQueryFilters()   // cross-branch by design — see FillCatalogueAsync
            .Where(a => a.CompanyId == _currentUser.CompanyId && a.BranchId == sourceBranchId && !a.IsDeleted)
            .ToListAsync(ct);
        if (allAccounts.Count == 0) return 0;

        var accounts = existingKeys.Count > 0
            ? allAccounts.Where(a => !existingKeys.Contains(a.Name)).ToList()
            : allAccounts;

        // ORDER MATTERS and the obvious sort is WRONG: "parents first" by
        // `ParentAccountId == null` only lifts the ROOTS, while a level-2
        // group ("Current Assets", parent = Assets) shares a bucket with its
        // own children ("Cash"). SQL Server's order within a bucket is
        // unspecified, so a child could be cloned before its parent existed —
        // silently producing a FLAT chart (parentless ledgers), which is the
        // exact defect this clone must not reintroduce. Sort by real DEPTH,
        // computed by walking the parent chain, so every parent is always
        // mapped before its children.
        // Depth must walk the FULL source tree (a skipped parent still
        // establishes its children's level), so build it from allAccounts.
        var parents = allAccounts.ToDictionary(a => a.Id, a => a.ParentAccountId);
        int Depth(ChartOfAccount a)
        {
            var depth = 0;
            var cursor = a.ParentAccountId;
            while (cursor is { } id && parents.TryGetValue(id, out var up) && depth < 32)
            {
                depth++;
                cursor = up;
            }
            return depth;
        }

        // Ledgers the target ALREADY holds, by name — a skipped parent must
        // resolve to that row, not be dropped (which would orphan its children).
        var existingByName = new Dictionary<string, Guid>(StringComparer.OrdinalIgnoreCase);
        foreach (var held in await _db.ChartOfAccounts
            .IgnoreQueryFilters()   // target branch, which the caller is not on
            .Where(a => a.CompanyId == _currentUser.CompanyId && a.BranchId == targetBranchId && !a.IsDeleted)
            .ToListAsync(ct))
            if (!existingByName.ContainsKey(held.Name)) existingByName[held.Name] = held.Id;

        var idMap = new Dictionary<Guid, Guid>();
        foreach (var source in accounts.OrderBy(Depth).ThenBy(a => a.Name))
        {
            var clone = new ChartOfAccount
            {
                Id = Guid.NewGuid(),
                CompanyId = source.CompanyId,
                BranchId = targetBranchId,
                Name = source.Name,
                AccountType = source.AccountType,
                IsGroup = source.IsGroup,
                IsSystemAccount = source.IsSystemAccount,
            };
            // Parent was copied in this batch (idMap), or already existed in
            // the target (existingByName) — otherwise it is genuinely absent
            // from the source tree and null is correct.
            if (source.ParentAccountId is { } parentId)
            {
                if (idMap.TryGetValue(parentId, out var mapped)) clone.ParentAccountId = mapped;
                else if (allAccounts.FirstOrDefault(a => a.Id == parentId) is { } parentRow
                         && existingByName.TryGetValue(parentRow.Name, out var held))
                    clone.ParentAccountId = held;
            }

            _db.ChartOfAccounts.Add(clone);
            idMap[source.Id] = clone.Id;
        }
        await _db.SaveChangesAsync(ct);
        return accounts.Count;
    }

    public async Task<BranchDto> UpdateAsync(Guid id, UpdateBranchRequest request, CancellationToken ct = default)
    {
        var branch = await FindAsync(id, ct);
        var name = request.Name?.Trim() ?? string.Empty;
        if (name.Length == 0) throw new AppException("Branch name is required.");
        if (await _db.Branches.AnyAsync(b => b.CompanyId == _currentUser.CompanyId && !b.IsDeleted
                                              && b.Id != id && b.Name.ToLower() == name.ToLower(), ct))
            throw new AppException($"A branch named '{name}' already exists.");

        if (branch.IsPrimary && !request.IsActive)
            throw new AppException("The primary branch can't be deactivated — every existing record is stamped with it.");

        if (!request.IsActive && branch.IsActive && await ActiveCountAsync(ct) <= 1)
            throw new AppException("At least one branch must stay active.");

        branch.Name = name;
        branch.City = request.City?.Trim();
        branch.Address = request.Address?.Trim();
        branch.Phone = request.Phone?.Trim();
        branch.IsActive = request.IsActive;
        await _db.SaveChangesAsync(ct);
        await _auditLogger.LogAsync("Updated", "Core.Branches", branch.Id,
            $"updated branch {branch.Name} (active: {branch.IsActive})", ct);

        return new BranchDto(branch.Id, branch.Name, branch.City, branch.Address, branch.Phone, branch.IsPrimary, branch.IsActive);
    }

    public async Task DeleteAsync(Guid id, CancellationToken ct = default)
    {
        var branch = await FindAsync(id, ct);
        if (branch.IsPrimary)
            throw new AppException("The primary branch can't be deleted — every existing record is stamped with it.");

        // A branch with books behind it is retired, never erased: soft-delete
        // would also orphan the warehouses and payroll rows that point here.
        var hasData =
            await _db.Orders.AnyAsync(o => o.BranchId == id, ct)
            || await _db.JournalEntries.AnyAsync(j => j.BranchId == id, ct)
            || await _db.Warehouses.AnyAsync(w => w.BranchId == id, ct);
        if (hasData)
            throw new AppException(
                $"'{branch.Name}' has orders, vouchers or warehouses against it — deactivate it instead of deleting it.");

        branch.IsDeleted = true;
        await _db.SaveChangesAsync(ct);
        await _auditLogger.LogAsync("Deleted", "Core.Branches", branch.Id,
            $"deleted branch {branch.Name}", ct);
    }

    private async Task<Branch> FindAsync(Guid id, CancellationToken ct)
        => await _db.Branches.SingleOrDefaultAsync(
            b => b.Id == id && b.CompanyId == _currentUser.CompanyId && !b.IsDeleted, ct)
            ?? throw new AppException("That branch doesn't exist.");

    private Task<int> ActiveCountAsync(CancellationToken ct)
        => _db.Branches.CountAsync(b => b.CompanyId == _currentUser.CompanyId && !b.IsDeleted && b.IsActive, ct);
}
