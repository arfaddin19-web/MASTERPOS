using System.Text.RegularExpressions;
using MasterPOS.Application.Accounting;
using MasterPOS.Application.Common;
using MasterPOS.Domain.Accounting;
using MasterPOS.Domain.Common;
using MasterPOS.Domain.Core;
using MasterPOS.Domain.Inventory;
using MasterPOS.Domain.Masters;
using MasterPOS.Domain.Sales;
using MasterPOS.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace MasterPOS.Application.Inventory;

/// <summary>Stock-count/adjustment vouchers. An adjustment targets one
/// warehouse: you count what's really on the shelves (the full sheet, or just
/// the products you selected) and the service posts every variance (counted −
/// system) straight to the ledger as ReferenceType Adjustment in the same
/// call — no Draft. The count is done in the product's base unit (matching
/// how the balances are computed).</summary>
public class StockAdjustmentService : IStockAdjustmentService
{
    private const string NumberPrefix = "SA";

    private readonly MasterPosDbContext _db;
    private readonly ICurrentUserContext _currentUser;
    private readonly IAuditLogger _auditLogger;
    private readonly IStockValueService _stockValue;

    public StockAdjustmentService(MasterPosDbContext db, ICurrentUserContext currentUser, IAuditLogger auditLogger, IStockValueService stockValue)
    {
        _db = db;
        _currentUser = currentUser;
        _auditLogger = auditLogger;
        _stockValue = stockValue;
    }

    public async Task<NextStockAdjustmentNumberDto> GetNextNumberAsync(DateOnly adjustmentDate, CancellationToken ct = default)
    {
        var fy = await FiscalYearResolver.ResolveAsync(_db, _currentUser.CompanyId, adjustmentDate, ct);
        var counter = await ResolveCounterAsync(fy, ct);
        var serial = counter.LastSerial + 1;
        return new NextStockAdjustmentNumberDto($"SA-{serial}-{fy.Label}", serial, fy.Label);
    }

    public async Task<IReadOnlyList<StockAdjustmentCountDto>> GetCountSheetAsync(Guid warehouseId, IReadOnlyList<Guid>? productIds = null, CancellationToken ct = default)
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

    public async Task<StockAdjustmentDto> CreateAsync(CreateStockAdjustmentRequest request, CancellationToken ct = default)
    {
        var warehouse = await ValidateWarehouseAsync(request.WarehouseId, ct);
        if (request.Lines.Count == 0)
            throw new AppException("Add at least one counted item.");

        // Reject anything that isn't a held-stock item before any of it is recorded.
        foreach (var line in request.Lines)
        {
            if (line.CountedQuantity < 0)
                throw new AppException("Counted quantity can't be negative.");
            await ValidateCountableProductAsync(line.ProductId, ct);
        }

        var fiscalYear = await FiscalYearResolver.ResolveAsync(
            _db, _currentUser.CompanyId, request.AdjustmentDate, ct);

        var adjustment = new StockAdjustment
        {
            CompanyId = _currentUser.CompanyId,
            BranchId = _currentUser.BranchId
                ?? throw new AppException("Your account has no default branch assigned."),
            AdjustmentNumber = await GenerateNumberAsync(fiscalYear, ct),
            WarehouseId = warehouse.Id,
            AdjustmentDate = request.AdjustmentDate,
            AdjustmentDateBs = ValidateBsDate(request.AdjustmentDateBs),
            Narration = request.Narration,
            Status = StockAdjustmentStatus.Posted,
            FiscalYearId = fiscalYear.Id,
        };
        _db.StockAdjustments.Add(adjustment);
        // Saved first so the DB-generated Id (NEWSEQUENTIALID()) is populated
        // back onto the tracked entity before the ledger entries reference it.
        await _db.SaveChangesAsync(ct);

        var anyVariance = false;
        var variances = new List<(Guid ProductId, decimal Variance)>();
        foreach (var line in request.Lines)
        {
            var system = await GetBalanceAsync(line.ProductId, adjustment.WarehouseId, ct);
            var variance = line.CountedQuantity - system;
            if (variance == 0)
                continue; // the count agreed with the books — nothing to post
            anyVariance = true;
            variances.Add((line.ProductId, variance));

            _db.StockAdjustmentLines.Add(new StockAdjustmentLine
            {
                StockAdjustmentId = adjustment.Id,
                ProductId = line.ProductId,
                SystemQuantity = system,
                CountedQuantity = line.CountedQuantity,
                Variance = variance,
            });
            _db.StockLedgerEntries.Add(new StockLedgerEntry
            {
                CompanyId = _currentUser.CompanyId,
                WarehouseId = adjustment.WarehouseId,
                ProductId = line.ProductId,
                MovementDate = adjustment.AdjustmentDate,
                QuantityIn = variance > 0 ? variance : 0,
                QuantityOut = variance < 0 ? -variance : 0,
                ReferenceType = StockReferenceType.Adjustment,
                ReferenceId = adjustment.Id,
                CreatedByUserId = _currentUser.UserId,
            });
        }

        if (!anyVariance)
        {
            // Only the header row exists so far — roll it back and refuse.
            _db.StockAdjustments.Remove(adjustment);
            await _db.SaveChangesAsync(ct);
            throw new AppException("Every counted quantity matches the books — nothing to adjust.");
        }

        await _db.SaveChangesAsync(ct);
        await _auditLogger.LogAsync("Posted", "Inventory.StockAdjustments", adjustment.Id,
            $"posted stock adjustment {adjustment.AdjustmentNumber} at '{warehouse.Name}'", ct);

        await PostAdjustmentJournalAsync(adjustment, variances, ct);

        return ToDto(await GetOwnedAsync(adjustment.Id, ct));
    }

    /// <summary>Perpetual inventory (decision 11/26/2026): a count variance
    /// moves stock VALUE as well as quantity, so the ledger has to follow.
    /// Shrinkage (counted below book) is the classic hidden loss and gets its
    /// OWN expense caption — Stock Adjustment, under Indirect Expenses —
    /// instead of hiding inside Cost of Goods Sold; an overage is credited
    /// back the same way.
    ///
    /// The value is FIFO, taken from the layers themselves: shrinkage burns
    /// the oldest units and an overage comes back at the rate the next unit
    /// would be valued at. Pricing it at the product's current PurchasePrice
    /// would drift away from the layers the moment a price moved, and
    /// Stock in Hand must keep matching Σ layers.</summary>
    private async Task PostAdjustmentJournalAsync(
        StockAdjustment adjustment, IReadOnlyList<(Guid ProductId, decimal Variance)> variances, CancellationToken ct)
    {
        if (variances.Count == 0) return;

        decimal netValue = 0m;
        foreach (var (productId, variance) in variances)
        {
            if (variance == 0m) continue;
            if (variance < 0m)
            {
                // Units vanish: burn the oldest layers for what they cost.
                netValue -= await _stockValue.ConsumeAsync(
                    adjustment.WarehouseId, productId, -variance, "Adjustment", adjustment.Id, ct);
            }
            else
            {
                // Units found: they arrive at the rate the next one would be
                // valued at, so the layers never take a step backwards.
                var unitCost = await _stockValue.NextCostAsync(adjustment.WarehouseId, productId, ct);
                netValue += await _stockValue.ReceiveAsync(
                    adjustment.WarehouseId, productId, variance, unitCost, "Adjustment", adjustment.Id, ct);
            }
        }
        netValue = Math.Round(netValue, 2);
        if (netValue == 0m) return; // valued at zero — quantity moved, value didn't

        var stockAccount = await AutopostJournalWriter.GetAccountAsync(_db, _currentUser.CompanyId, "Stock in Hand", AccountType.Asset, ct);
        var adjustmentAccount = await AutopostJournalWriter.GetAccountAsync(_db, _currentUser.CompanyId, "Stock Adjustment", AccountType.Expense, ct);
        var journalNumber = await AutopostJournalWriter.GenerateJournalNumberAsync(_db, _currentUser.CompanyId, ct);

        var journalLines = netValue < 0m
            ? new List<(Guid AccountId, decimal Debit, decimal Credit, string? Narration)>
            {
                (adjustmentAccount.Id, Math.Abs(netValue), 0m, "Stock counted short (shrinkage)"),
                (stockAccount.Id, 0m, Math.Abs(netValue), "Stock value written off"),
            }
            : new List<(Guid AccountId, decimal Debit, decimal Credit, string? Narration)>
            {
                (stockAccount.Id, netValue, 0m, "Stock found over count"),
                (adjustmentAccount.Id, 0m, netValue, "Stock overage credited"),
            };

        var title = netValue < 0m
            ? $"Stock adjustment {adjustment.AdjustmentNumber} — shrinkage Rs. {Math.Abs(netValue):0.00}"
            : $"Stock adjustment {adjustment.AdjustmentNumber} — overage Rs. {netValue:0.00}";
        var entry = AutopostJournalWriter.BuildEntry(
            _currentUser.CompanyId, adjustment.BranchId, journalNumber, title,
            journalLines, VoucherTypes.Journal, adjustment.AdjustmentNumber);
        _db.JournalEntries.Add(entry);
        await _db.SaveChangesAsync(ct);
        await _auditLogger.LogAsync("Posted", "Accounting.JournalEntries", entry.Id,
            $"auto-posted stock adjustment journal {journalNumber} (Rs. {netValue:0.00})", ct);
    }

    public async Task<StockAdjustmentDto> GetAsync(Guid id, CancellationToken ct = default)
        => ToDto(await GetOwnedAsync(id, ct));

    public async Task<IReadOnlyList<StockAdjustmentDto>> ListAsync(string? status = null, Guid? productId = null, Guid? warehouseId = null, CancellationToken ct = default)
    {
        var query = _db.StockAdjustments
            .Include(s => s.Warehouse)
            .Include(s => s.Lines).ThenInclude(l => l.Product)
            .Where(s => s.CompanyId == _currentUser.CompanyId && !s.IsDeleted)
            .ForActiveBranch(_currentUser.BranchId, s => s.BranchId);

        if (!string.IsNullOrWhiteSpace(status))
        {
            if (!Enum.TryParse<StockAdjustmentStatus>(status, ignoreCase: true, out var parsed))
                throw new AppException($"Unknown status '{status}'.");
            query = query.Where(s => s.Status == parsed);
        }
        if (productId is { } p)
            query = query.Where(s => s.Lines.Any(l => l.ProductId == p));
        if (warehouseId is { } w)
            query = query.Where(s => s.WarehouseId == w);

        var adjustments = await query.OrderByDescending(s => s.AdjustmentDate).ThenByDescending(s => s.CreatedAtUtc).ToListAsync(ct);
        return adjustments.Select(ToDto).ToList();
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
            throw new AppException($"'{product.Name}' is a {product.ProductType} product — only Inventory and Raw items are counted.");
    }

    /// <summary>Finds (or creates on demand) the per-company, per-fiscal-year "SA"
    /// serial counter and repairs it first whenever it has drifted behind the
    /// highest adjustment serial actually on file. Healing stays inside the one
    /// fiscal year so the next year's first adjustment still starts at "SA-1".</summary>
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

        var existing = await _db.StockAdjustments
            .Where(t => t.CompanyId == companyId && !t.IsDeleted && t.AdjustmentNumber.StartsWith(NumberPrefix + "-")
                && (t.FiscalYearId == fy.Id
                    || (t.FiscalYearId == null && t.AdjustmentDate >= fy.StartDate && t.AdjustmentDate <= fy.EndDate)))
            .Select(t => t.AdjustmentNumber)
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

    /// <summary>Parses "SA-3-83/84" down to its serial.</summary>
    private static int ParseSerial(string number)
    {
        var m = Regex.Match(number, @"^SA-(\d+)(?:-\d{2}/\d{2})?$");
        return m.Success && int.TryParse(m.Groups[1].Value, out var serial) ? serial : 0;
    }

    /// <summary>Advances the per-company, per-fiscal-year "SA" serial counter
    /// and returns the next adjustment number ("SA-1-83/84").</summary>
    private async Task<string> GenerateNumberAsync(FiscalYear fy, CancellationToken ct)
    {
        var counter = await ResolveCounterAsync(fy, ct);
        counter.LastSerial += 1;
        await _db.SaveChangesAsync(ct);
        return $"SA-{counter.LastSerial}-{fy.Label}";
    }

    private static string? ValidateBsDate(string? adjustmentDateBs)
    {
        if (string.IsNullOrWhiteSpace(adjustmentDateBs))
            return null;
        var trimmed = adjustmentDateBs.Trim();
        if (!Regex.IsMatch(trimmed, @"^\d{4}/\d{2}/\d{2}$"))
            throw new AppException("Adjustment date (Nepali) must be in yyyy/MM/dd format.");
        return trimmed;
    }

    private async Task<StockAdjustment> GetOwnedAsync(Guid id, CancellationToken ct)
    {
        var adjustment = await _db.StockAdjustments
            .Include(s => s.Warehouse)
            .Include(s => s.Lines).ThenInclude(l => l.Product)
            .SingleOrDefaultAsync(s => s.Id == id && s.CompanyId == _currentUser.CompanyId && !s.IsDeleted, ct);
        return adjustment ?? throw new AppException("Stock adjustment not found.");
    }

    private static StockAdjustmentDto ToDto(StockAdjustment s) => new(
        s.Id, s.AdjustmentNumber,
        s.WarehouseId, s.Warehouse.Name,
        s.AdjustmentDate, s.AdjustmentDateBs, s.Narration, s.Status.ToString(),
        s.Lines.Select(l => new StockAdjustmentLineDto(
            l.Id, l.ProductId, l.Product.Name, l.SystemQuantity, l.CountedQuantity, l.Variance)).ToList());
}