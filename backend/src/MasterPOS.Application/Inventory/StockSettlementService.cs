using System.Text.RegularExpressions;
using MasterPOS.Application.Common;
using MasterPOS.Domain.Common;
using MasterPOS.Domain.Core;
using MasterPOS.Domain.Inventory;
using MasterPOS.Domain.Masters;
using MasterPOS.Domain.Sales;
using MasterPOS.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace MasterPOS.Application.Inventory;

/// <summary>Damaged/expired/lost stock write-off vouchers. A settlement targets
/// one warehouse: you pick the affected products and type how much of each has
/// to come out of stock, and the service posts one negative StockLedgerEntry
/// (ReferenceType=Settlement) per line in the same call — no Draft. The
/// write-off is done in the product's base unit (matching how the balances are
/// computed) and can never exceed the stock on hand.</summary>
public class StockSettlementService : IStockSettlementService
{
    private const string NumberPrefix = "SS";

    private readonly MasterPosDbContext _db;
    private readonly ICurrentUserContext _currentUser;
    private readonly IAuditLogger _auditLogger;

    public StockSettlementService(MasterPosDbContext db, ICurrentUserContext currentUser, IAuditLogger auditLogger)
    {
        _db = db;
        _currentUser = currentUser;
        _auditLogger = auditLogger;
    }

    public async Task<NextStockSettlementNumberDto> GetNextNumberAsync(DateOnly settlementDate, CancellationToken ct = default)
    {
        var fy = await FiscalYearResolver.ResolveAsync(_db, _currentUser.CompanyId, settlementDate, ct);
        var counter = await ResolveCounterAsync(fy, ct);
        var serial = counter.LastSerial + 1;
        return new NextStockSettlementNumberDto($"SS-{serial}-{fy.Label}", serial, fy.Label);
    }

    public async Task<IReadOnlyList<StockAdjustmentCountDto>> GetSettleSheetAsync(Guid warehouseId, IReadOnlyList<Guid>? productIds = null, CancellationToken ct = default)
    {
        await ValidateWarehouseAsync(warehouseId, ct);

        var balances = await _db.StockLedgerEntries
            .Where(e => e.CompanyId == _currentUser.CompanyId && e.WarehouseId == warehouseId)
            .GroupBy(e => e.ProductId)
            .Select(g => new { ProductId = g.Key, Balance = g.Sum(e => e.QuantityIn) - g.Sum(e => e.QuantityOut) })
            .ToDictionaryAsync(g => g.ProductId, g => g.Balance, ct);

        var products = _db.Products
            .Where(p => p.CompanyId == _currentUser.CompanyId && !p.IsDeleted && p.IsActive)
            .Select(p => new { p.Id, p.Name, UnitName = p.Unit.Name, p.ProductType });

        if (productIds is { Count: > 0 })
            products = products.Where(p => productIds.Contains(p.Id));

        var matched = await products.ToListAsync(ct);

        return matched
            .Where(p => p.ProductType is ProductType.Inventory or ProductType.Raw)
            .Select(p => new StockAdjustmentCountDto(
                p.Id, p.Name, p.UnitName, balances.GetValueOrDefault(p.Id)))
            .OrderBy(c => c.ProductName)
            .ToList();
    }

    public async Task<StockSettlementDto> CreateAsync(CreateStockSettlementRequest request, CancellationToken ct = default)
    {
        var warehouse = await ValidateWarehouseAsync(request.WarehouseId, ct);
        if (request.Lines.Count == 0)
            throw new AppException("Add at least one item to write off.");

        // Collapse any accidental duplicate picks, then reject non-stock items
        // before a single row is recorded.
        var merged = request.Lines
            .GroupBy(l => l.ProductId)
            .Select(g => new CreateStockSettlementLineRequest(
                g.Key,
                g.Sum(x => x.WriteOffQuantity),
                g.Select(x => x.Reason).FirstOrDefault(r => !string.IsNullOrWhiteSpace(r))))
            .ToList();

        foreach (var line in merged)
        {
            if (line.WriteOffQuantity <= 0)
                throw new AppException("Write-off quantity must be greater than zero.");
            await ValidateCountableProductAsync(line.ProductId, ct);
        }

        var fiscalYear = await FiscalYearResolver.ResolveAsync(
            _db, _currentUser.CompanyId, request.SettlementDate, ct);

        // Read every line's book balance first and reject anything that writes
        // off more than is on the shelf — the number is only minted and the
        // header saved once we know the whole voucher is valid, so a rejected
        // write-off never leaves an empty "SS-" header behind.
        var settledLines = new List<(CreateStockSettlementLineRequest Line, decimal System)>();
        foreach (var line in merged)
        {
            var system = await GetBalanceAsync(line.ProductId, warehouse.Id, ct);
            if (line.WriteOffQuantity > system)
            {
                var product = await _db.Products
                    .Where(p => p.Id == line.ProductId)
                    .Select(p => p.Name)
                    .FirstOrDefaultAsync(ct) ?? "The selected product";
                throw new AppException(
                    $"Can't write off {line.WriteOffQuantity:0.###} of '{product}' — only {system:0.###} in stock at '{warehouse.Name}'.");
            }
            settledLines.Add((line, system));
        }

        var settlement = new StockSettlement
        {
            CompanyId = _currentUser.CompanyId,
            BranchId = _currentUser.BranchId
                ?? throw new AppException("Your account has no default branch assigned."),
            SettlementNumber = await GenerateNumberAsync(fiscalYear, ct),
            WarehouseId = warehouse.Id,
            SettlementDate = request.SettlementDate,
            SettlementDateBs = ValidateBsDate(request.SettlementDateBs),
            Reason = NormalizeReason(request.Reason),
            Narration = request.Narration,
            Status = StockSettlementStatus.Posted,
            FiscalYearId = fiscalYear.Id,
        };
        _db.StockSettlements.Add(settlement);
        // Saved first so the DB-generated Id (NEWSEQUENTIALID()) is populated
        // back onto the tracked entity before the ledger entries reference it.
        await _db.SaveChangesAsync(ct);

        foreach (var (line, system) in settledLines)
        {
            _db.StockSettlementLines.Add(new StockSettlementLine
            {
                StockSettlementId = settlement.Id,
                ProductId = line.ProductId,
                SystemQuantity = system,
                WriteOffQuantity = line.WriteOffQuantity,
                Reason = NormalizeReason(line.Reason),
            });
            _db.StockLedgerEntries.Add(new StockLedgerEntry
            {
                CompanyId = _currentUser.CompanyId,
                WarehouseId = settlement.WarehouseId,
                ProductId = line.ProductId,
                MovementDate = settlement.SettlementDate,
                QuantityIn = 0,
                QuantityOut = line.WriteOffQuantity,
                ReferenceType = StockReferenceType.Settlement,
                ReferenceId = settlement.Id,
                CreatedByUserId = _currentUser.UserId,
            });
        }

        await _db.SaveChangesAsync(ct);
        await _auditLogger.LogAsync("Posted", "Inventory.StockSettlements", settlement.Id,
            $"posted stock settlement {settlement.SettlementNumber} at '{warehouse.Name}' ({settledLines.Count} item(s))", ct);

        return ToDto(await GetOwnedAsync(settlement.Id, ct));
    }

    public async Task<StockSettlementDto> GetAsync(Guid id, CancellationToken ct = default)
        => ToDto(await GetOwnedAsync(id, ct));

    public async Task<IReadOnlyList<StockSettlementDto>> ListAsync(string? status = null, Guid? productId = null, Guid? warehouseId = null, CancellationToken ct = default)
    {
        var query = _db.StockSettlements
            .Include(s => s.Warehouse)
            .Include(s => s.Lines).ThenInclude(l => l.Product).ThenInclude(p => p.Unit)
            .Where(s => s.CompanyId == _currentUser.CompanyId && !s.IsDeleted)
            .ForActiveBranch(_currentUser.BranchId, s => s.BranchId);

        if (!string.IsNullOrWhiteSpace(status))
        {
            if (!Enum.TryParse<StockSettlementStatus>(status, ignoreCase: true, out var parsed))
                throw new AppException($"Unknown status '{status}'.");
            query = query.Where(s => s.Status == parsed);
        }
        if (productId is { } p)
            query = query.Where(s => s.Lines.Any(l => l.ProductId == p));
        if (warehouseId is { } w)
            query = query.Where(s => s.WarehouseId == w);

        var settlements = await query.OrderByDescending(s => s.SettlementDate).ThenByDescending(s => s.CreatedAtUtc).ToListAsync(ct);
        return settlements.Select(ToDto).ToList();
    }

    private async Task<decimal> GetBalanceAsync(Guid productId, Guid warehouseId, CancellationToken ct)
        => await _db.StockLedgerEntries
            .Where(e => e.CompanyId == _currentUser.CompanyId
                && e.ProductId == productId && e.WarehouseId == warehouseId)
            .SumAsync(e => (decimal?)(e.QuantityIn - e.QuantityOut), ct) ?? 0m;

    private async Task<Warehouse> ValidateWarehouseAsync(Guid warehouseId, CancellationToken ct)
        => await _db.Warehouses.SingleOrDefaultAsync(
            w => w.Id == warehouseId && w.CompanyId == _currentUser.CompanyId && !w.IsDeleted, ct)
            ?? throw new AppException("The selected warehouse does not exist.");

    private async Task ValidateCountableProductAsync(Guid productId, CancellationToken ct)
    {
        var product = await _db.Products.SingleOrDefaultAsync(
            p => p.Id == productId && p.CompanyId == _currentUser.CompanyId && !p.IsDeleted, ct)
            ?? throw new AppException("The selected product does not exist.");
        if (product.ProductType is not (ProductType.Inventory or ProductType.Raw))
            throw new AppException($"'{product.Name}' is a {product.ProductType} product — only Inventory and Raw items can be written off.");
    }

    private static string? NormalizeReason(string? reason)
    {
        if (string.IsNullOrWhiteSpace(reason))
            return null;
        var trimmed = reason.Trim();
        if (trimmed.Length > 30)
            trimmed = trimmed[..30];
        return trimmed;
    }

    /// <summary>Finds (or creates on demand) the per-company, per-fiscal-year "SS"
    /// serial counter and repairs it first whenever it has drifted behind the
    /// highest settlement serial actually on file. Healing stays inside the one
    /// fiscal year so the next year's first settlement still starts at "SS-1".</summary>
    private async Task<BillSerialCounter> ResolveCounterAsync(FiscalYear fy, CancellationToken ct)
    {
        var companyId = _currentUser.CompanyId;
        var counter = await _db.BillSerialCounters
            .SingleOrDefaultAsync(c => c.CompanyId == companyId && c.Key == NumberPrefix && c.FiscalYearId == fy.Id && !c.IsDeleted, ct);
        if (counter is null)
        {
            counter = new BillSerialCounter { CompanyId = companyId, Key = NumberPrefix, FiscalYearId = fy.Id, LastSerial = 0 };
            _db.BillSerialCounters.Add(counter);
            await _db.SaveChangesAsync(ct);
        }

        var existing = await _db.StockSettlements
            .Where(t => t.CompanyId == companyId && !t.IsDeleted && t.SettlementNumber.StartsWith(NumberPrefix + "-")
                && (t.FiscalYearId == fy.Id
                    || (t.FiscalYearId == null && t.SettlementDate >= fy.StartDate && t.SettlementDate <= fy.EndDate)))
            .Select(t => t.SettlementNumber)
            .ToListAsync(ct);
        var highest = existing
            .Select(ParseSerial)
            .DefaultIfEmpty(0)
            .Max();
        if (counter.LastSerial < highest)
        {
            counter.LastSerial = highest;
            await _db.SaveChangesAsync(ct);
        }

        return counter;
    }

    /// <summary>Parses "SS-3-83/84" down to its serial.</summary>
    private static int ParseSerial(string number)
    {
        var m = Regex.Match(number, @"^SS-(\d+)(?:-\d{2}/\d{2})?$");
        return m.Success && int.TryParse(m.Groups[1].Value, out var serial) ? serial : 0;
    }

    /// <summary>Advances the per-company, per-fiscal-year "SS" serial counter
    /// and returns the next settlement number ("SS-1-83/84").</summary>
    private async Task<string> GenerateNumberAsync(FiscalYear fy, CancellationToken ct)
    {
        var counter = await ResolveCounterAsync(fy, ct);
        counter.LastSerial += 1;
        await _db.SaveChangesAsync(ct);
        return $"SS-{counter.LastSerial}-{fy.Label}";
    }

    private static string? ValidateBsDate(string? settlementDateBs)
    {
        if (string.IsNullOrWhiteSpace(settlementDateBs))
            return null;
        var trimmed = settlementDateBs.Trim();
        if (!Regex.IsMatch(trimmed, @"^\d{4}/\d{2}/\d{2}$"))
            throw new AppException("Settlement date (Nepali) must be in yyyy/MM/dd format.");
        return trimmed;
    }

    private async Task<StockSettlement> GetOwnedAsync(Guid id, CancellationToken ct)
    {
        var settlement = await _db.StockSettlements
            .Include(s => s.Warehouse)
            .Include(s => s.Lines).ThenInclude(l => l.Product).ThenInclude(p => p.Unit)
            .SingleOrDefaultAsync(s => s.Id == id && s.CompanyId == _currentUser.CompanyId && !s.IsDeleted, ct);
        return settlement ?? throw new AppException("Stock settlement not found.");
    }

    private static StockSettlementDto ToDto(StockSettlement s) => new(
        s.Id, s.SettlementNumber,
        s.WarehouseId, s.Warehouse.Name,
        s.SettlementDate, s.SettlementDateBs, s.Reason, s.Narration, s.Status.ToString(),
        s.Lines.Select(l => new StockSettlementLineDto(
            l.Id, l.ProductId, l.Product.Name, l.Product.Unit.Name,
            l.SystemQuantity, l.WriteOffQuantity, l.SystemQuantity - l.WriteOffQuantity, l.Reason)).ToList());
}
