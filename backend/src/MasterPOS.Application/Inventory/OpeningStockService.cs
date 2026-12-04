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

/// <summary>Opening-stock vouchers (see IOpeningStockService for the flow —
/// manual creates post immediately, carry-forward previews the previous
/// fiscal year's closing balances into an editable Draft).</summary>
public class OpeningStockService : IOpeningStockService
{
    private const string NumberPrefix = "OS";

    private readonly MasterPosDbContext _db;
    private readonly ICurrentUserContext _currentUser;

    public OpeningStockService(MasterPosDbContext db, ICurrentUserContext currentUser)
    {
        _db = db;
        _currentUser = currentUser;
    }

    public async Task<NextOpeningStockNumberDto> GetNextNumberAsync(DateOnly openingDate, CancellationToken ct = default)
    {
        var fy = await FiscalYearResolver.ResolveAsync(_db, _currentUser.CompanyId, openingDate, ct);
        var counter = await ResolveCounterAsync(fy, ct);
        var serial = counter.LastSerial + 1;
        return new NextOpeningStockNumberDto($"OS-{serial}-{fy.Label}", serial, fy.Label);
    }

    public async Task<CarryForwardPreviewDto> GetCarryForwardAsync(Guid warehouseId, DateOnly openingDate, CancellationToken ct = default)
    {
        await ValidateWarehouseAsync(warehouseId, ct);

        // Closing stock of the previous fiscal year = each product's ledger
        // balance on the last day of that fiscal year. The previous year is
        // looked up in the FiscalYears table, so a year that had no
        // transactions simply carries forward nothing.
        var (previousLabel, previousFyEnd) = await PreviousFiscalYearAsync(openingDate, ct);

        var balances = await _db.StockLedgerEntries
            .Where(e => e.CompanyId == _currentUser.CompanyId && e.WarehouseId == warehouseId && e.MovementDate <= previousFyEnd)
            .GroupBy(e => e.ProductId)
            .Select(g => new { ProductId = g.Key, Balance = g.Sum(e => e.QuantityIn) - g.Sum(e => e.QuantityOut) })
            .ToListAsync(ct);

        var products = await _db.Products
            .Where(p => balances.Select(b => b.ProductId).Contains(p.Id))
            .ToListAsync(ct);

        var lines = balances
            .Where(b => b.Balance > 0)
            .OrderBy(b => products.First(p => p.Id == b.ProductId).Name)
            .Select(b =>
            {
                var product = products.First(p => p.Id == b.ProductId);
                return new CarryForwardLineDto(b.ProductId, product.Name, b.Balance, product.PurchasePrice);
            })
            .ToList();

        var warehouse = await _db.Warehouses.SingleAsync(w => w.Id == warehouseId, ct);
        return new CarryForwardPreviewDto(warehouseId, warehouse.Name, openingDate, previousLabel, lines);
    }

    public async Task<OpeningStockDto> CreateAsync(CreateOpeningStockRequest request, CancellationToken ct = default)
    {
        await ValidateLinesAsync(request, ct);
        await ValidateWarehouseAsync(request.WarehouseId, ct);

        await using var tx = await _db.Database.BeginTransactionAsync(ct);
        var fiscalYear = await FiscalYearResolver.ResolveAsync(
            _db, _currentUser.CompanyId, request.OpeningDate, ct);
        var voucher = new OpeningStock
        {
            CompanyId = _currentUser.CompanyId,
            VoucherNumber = await GenerateNumberAsync(fiscalYear, ct),
            WarehouseId = request.WarehouseId,
            OpeningDate = request.OpeningDate,
            OpeningDateBs = ValidateBsDate(request.OpeningDateBs),
            Narration = request.Narration,
            Status = OpeningStockStatus.Posted,
            FiscalYearId = fiscalYear.Id,
        };
        await EnsureNoDuplicateOpeningsAsync(voucher, request.Lines, ct);
        ApplyLines(voucher, request.Lines);

        _db.OpeningStocks.Add(voucher);
        await _db.SaveChangesAsync(ct);
        await PostCommonAsync(voucher, request.Lines, ct);
        await tx.CommitAsync(ct);

        return ToDto(await GetOwnedAsync(voucher.Id, ct));
    }

    public async Task<OpeningStockDto> CreateDraftAsync(CreateOpeningStockRequest request, CancellationToken ct = default)
    {
        await ValidateLinesAsync(request, ct);
        await ValidateWarehouseAsync(request.WarehouseId, ct);

        var fiscalYear = await FiscalYearResolver.ResolveAsync(
            _db, _currentUser.CompanyId, request.OpeningDate, ct);

        var voucher = new OpeningStock
        {
            CompanyId = _currentUser.CompanyId,
            VoucherNumber = await GenerateNumberAsync(fiscalYear, ct),
            WarehouseId = request.WarehouseId,
            OpeningDate = request.OpeningDate,
            OpeningDateBs = ValidateBsDate(request.OpeningDateBs),
            Narration = request.Narration,
            Status = OpeningStockStatus.Draft,
            FiscalYearId = fiscalYear.Id,
        };
        ApplyLines(voucher, request.Lines);

        _db.OpeningStocks.Add(voucher);
        await _db.SaveChangesAsync(ct);

        return ToDto(await GetOwnedAsync(voucher.Id, ct));
    }

    public async Task<OpeningStockDto> UpdateAsync(Guid id, CreateOpeningStockRequest request, CancellationToken ct = default)
    {
        var voucher = await GetOwnedAsync(id, ct);
        if (voucher.Status != OpeningStockStatus.Draft)
            throw new AppException("Only a Draft opening stock voucher can be edited.");

        await ValidateLinesAsync(request, ct);
        await ValidateWarehouseAsync(request.WarehouseId, ct);

        voucher.WarehouseId = request.WarehouseId;
        voucher.OpeningDate = request.OpeningDate;
        voucher.OpeningDateBs = ValidateBsDate(request.OpeningDateBs);
        voucher.Narration = request.Narration;
        voucher.ModifiedAtUtc = DateTime.UtcNow;

        _db.OpeningStockLines.RemoveRange(voucher.Lines);
        ApplyLines(voucher, request.Lines);
        await _db.SaveChangesAsync(ct);

        return ToDto(await GetOwnedAsync(id, ct));
    }

    public async Task<OpeningStockDto> PostAsync(Guid id, CancellationToken ct = default)
    {
        var voucher = await GetOwnedAsync(id, ct);
        if (voucher.Status != OpeningStockStatus.Draft)
            throw new AppException("This opening stock voucher is already posted.");

        await using var tx = await _db.Database.BeginTransactionAsync(ct);
        await EnsureNoDuplicateOpeningsAsync(voucher, voucher.Lines.Select(l => new CreateOpeningStockLineRequest(l.ProductId, l.Quantity, l.UnitCost)).ToList(), ct);
        voucher.Status = OpeningStockStatus.Posted;
        await _db.SaveChangesAsync(ct);
        await PostCommonAsync(voucher, voucher.Lines.Select(l => new CreateOpeningStockLineRequest(l.ProductId, l.Quantity, l.UnitCost)).ToList(), ct);
        await tx.CommitAsync(ct);

        return ToDto(await GetOwnedAsync(id, ct));
    }

    public async Task<OpeningStockDto> GetAsync(Guid id, CancellationToken ct = default)
        => ToDto(await GetOwnedAsync(id, ct));

    public async Task<IReadOnlyList<OpeningStockDto>> ListAsync(CancellationToken ct = default)
    {
        var vouchers = await _db.OpeningStocks
            .Include(o => o.Warehouse)
            .Include(o => o.Lines).ThenInclude(l => l.Product)
            .Where(o => o.CompanyId == _currentUser.CompanyId && !o.IsDeleted)
            .OrderByDescending(o => o.OpeningDate)
            .ThenByDescending(o => o.VoucherNumber)
            .ToListAsync(ct);
        return vouchers.Select(ToDto).ToList();
    }

    // ---- shared helpers ----

    /// <summary>Writes one OpeningStock ledger entry per line and backfills a
    /// zero/unset PurchasePrice with the line's unit cost (so valuation doesn't
    /// silently price the new stock at zero).</summary>
    private async Task PostCommonAsync(OpeningStock voucher, IReadOnlyList<CreateOpeningStockLineRequest> lines, CancellationToken ct)
    {
        foreach (var line in lines)
        {
            _db.StockLedgerEntries.Add(new StockLedgerEntry
            {
                CompanyId = _currentUser.CompanyId,
                WarehouseId = voucher.WarehouseId,
                ProductId = line.ProductId,
                MovementDate = voucher.OpeningDate,
                QuantityIn = line.Quantity,
                ReferenceType = StockReferenceType.OpeningStock,
                ReferenceId = voucher.Id,
                CreatedByUserId = _currentUser.UserId,
            });

            var product = await _db.Products.SingleAsync(p => p.Id == line.ProductId, ct);
            if (line.UnitCost > 0 && product.PurchasePrice == 0)
            {
                product.PurchasePrice = line.UnitCost;
                product.ModifiedByUserId = _currentUser.UserId;
            }
        }
        await _db.SaveChangesAsync(ct);
    }

    /// <summary>A product/warehouse can only be opened once per fiscal year
    /// (later years arrive via carry-forward).</summary>
    private async Task EnsureNoDuplicateOpeningsAsync(OpeningStock voucher, IReadOnlyList<CreateOpeningStockLineRequest> lines, CancellationToken ct)
    {
        // Compare by fiscal year (falling back to its date range for vouchers
        // written before the FiscalYears table existed) so repeats count
        // against the same year.
        var fy = voucher.FiscalYearId is Guid fyId
            ? await _db.FiscalYears.SingleOrDefaultAsync(f => f.Id == fyId && !f.IsDeleted, ct)
            : null;
        var fiscal = fy?.Label ?? string.Empty;
        var requested = lines.Select(l => l.ProductId).Distinct().ToList();
        var alreadyOpenProductIds = await _db.OpeningStocks
            .Where(o => o.CompanyId == _currentUser.CompanyId && !o.IsDeleted && o.Status == OpeningStockStatus.Posted && o.Id != voucher.Id
                && (o.FiscalYearId == voucher.FiscalYearId
                    || (fy != null && o.FiscalYearId == null
                        && o.OpeningDate >= fy.StartDate && o.OpeningDate <= fy.EndDate)))
            .Include(o => o.Lines)
            .ToListAsync(ct);
        var conflicts = alreadyOpenProductIds
            .SelectMany(o => o.Lines.Where(l => requested.Contains(l.ProductId)).Select(l => l.Product.Name))
            .Distinct()
            .ToList();
        if (conflicts.Count > 0)
            throw new AppException($"'{string.Join("', '", conflicts)}' already has an opening stock posted for fiscal year {fiscal} — correct a mistake with a Stock Adjustment.");
    }

    private async Task ValidateLinesAsync(CreateOpeningStockRequest request, CancellationToken ct)
    {
        if (request.Lines.Count == 0)
            throw new AppException("Add at least one item to the opening.");
        if (request.Lines.Any(l => l.Quantity < 0))
            throw new AppException("Opening quantity can't be negative.");
        if (request.Lines.Any(l => l.UnitCost < 0))
            throw new AppException("Unit cost can't be negative.");
        if (request.Lines.GroupBy(l => l.ProductId).Any(g => g.Count() > 1))
            throw new AppException("An item appears more than once on this opening.");

        var ids = request.Lines.Select(l => l.ProductId).Distinct().ToList();
        var products = await _db.Products
            .Where(p => ids.Contains(p.Id) && p.CompanyId == _currentUser.CompanyId && !p.IsDeleted)
            .ToListAsync(ct);
        foreach (var line in request.Lines)
        {
            var product = products.SingleOrDefault(p => p.Id == line.ProductId)
                ?? throw new AppException("The selected product does not exist.");
            if (product.ProductType is ProductType.Service or ProductType.Consumable)
                throw new AppException($"'{product.Name}' is a {product.ProductType} product — it doesn't hold its own stock.");
        }
    }

    private void ApplyLines(OpeningStock voucher, IReadOnlyList<CreateOpeningStockLineRequest> lines)
    {
        foreach (var line in lines)
        {
            voucher.Lines.Add(new OpeningStockLine
            {
                ProductId = line.ProductId,
                Quantity = line.Quantity,
                UnitCost = line.UnitCost,
                CreatedByUserId = _currentUser.UserId,
            });
        }
    }

    /// <summary>Finds (or creates on demand) the per-company, per-fiscal-year "OS"
    /// serial counter and repairs it first whenever it has drifted behind the
    /// highest opening voucher serial actually on file. Healing stays inside
    /// the one fiscal year so the next year's first voucher still starts at
    /// "OS-1".</summary>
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

        var existing = await _db.OpeningStocks
            .Where(o => o.CompanyId == companyId && !o.IsDeleted && o.VoucherNumber.StartsWith(NumberPrefix + "-")
                && (o.FiscalYearId == fy.Id
                    || (o.FiscalYearId == null && o.OpeningDate >= fy.StartDate && o.OpeningDate <= fy.EndDate)))
            .Select(o => o.VoucherNumber)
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

    /// <summary>Parses "OS-3-83/84" down to its serial.</summary>
    private static int ParseSerial(string number)
    {
        var m = Regex.Match(number, @"^OS-(\d+)(?:-\d{2}/\d{2})?$");
        return m.Success && int.TryParse(m.Groups[1].Value, out var serial) ? serial : 0;
    }

    /// <summary>Advances the per-company, per-fiscal-year "OS" serial counter
    /// and returns the next opening voucher number ("OS-1-83/84").</summary>
    private async Task<string> GenerateNumberAsync(FiscalYear fy, CancellationToken ct)
    {
        var counter = await ResolveCounterAsync(fy, ct);
        counter.LastSerial += 1;
        await _db.SaveChangesAsync(ct);
        return $"OS-{counter.LastSerial}-{fy.Label}";
    }

    /// <summary>Returns the fiscal year that immediately precedes the one
    /// containing <paramref name="date"/> and its last calendar day. If the
    /// provider hasn't stored a row for that earlier year, the cutoff falls
    /// back to the day before the current year starts.</summary>
    private async Task<(string Label, DateOnly EndDate)> PreviousFiscalYearAsync(DateOnly date, CancellationToken ct)
    {
        var current = await FiscalYearResolver.ResolveAsync(_db, _currentUser.CompanyId, date, ct);
        var previous = await _db.FiscalYears
            .Where(f => f.CompanyId == _currentUser.CompanyId && !f.IsDeleted && f.EndDate < current.StartDate)
            .OrderByDescending(f => f.EndDate)
            .FirstOrDefaultAsync(ct);
        if (previous is not null)
            return (previous.Label, previous.EndDate);

        var bsStart = current.StartDate.Year - 57; // the label's starting BS year
        return ($"{bsStart % 100:00}/{(bsStart + 1) % 100:00}", current.StartDate.AddDays(-1));
    }

    private static string? ValidateBsDate(string? openingDateBs)
    {
        if (string.IsNullOrWhiteSpace(openingDateBs))
            return null;
        var trimmed = openingDateBs.Trim();
        if (!Regex.IsMatch(trimmed, @"^\d{4}/\d{2}/\d{2}$"))
            throw new AppException("Opening date (Nepali) must be in yyyy/MM/dd format.");
        return trimmed;
    }

    private async Task ValidateWarehouseAsync(Guid warehouseId, CancellationToken ct)
    {
        if (!await _db.Warehouses.AnyAsync(w => w.Id == warehouseId && w.CompanyId == _currentUser.CompanyId && !w.IsDeleted, ct))
            throw new AppException("The selected warehouse does not exist.");
    }

    private async Task<OpeningStock> GetOwnedAsync(Guid id, CancellationToken ct)
    {
        var voucher = await _db.OpeningStocks
            .Include(o => o.Warehouse)
            .Include(o => o.Lines).ThenInclude(l => l.Product)
            .SingleOrDefaultAsync(o => o.Id == id && o.CompanyId == _currentUser.CompanyId && !o.IsDeleted, ct);
        return voucher ?? throw new AppException("Opening stock voucher not found.");
    }

    private static OpeningStockDto ToDto(OpeningStock o) => new(
        o.Id,
        o.VoucherNumber,
        o.WarehouseId,
        o.Warehouse.Name,
        o.OpeningDate,
        o.OpeningDateBs,
        o.Narration,
        o.Status.ToString(),
        o.Lines.Sum(l => l.Quantity * l.UnitCost),
        o.Lines
            .OrderBy(l => l.Product.Name)
            .Select(l => new OpeningStockLineDto(l.Id, l.ProductId, l.Product.Name, l.Quantity, l.UnitCost))
            .ToList());
}