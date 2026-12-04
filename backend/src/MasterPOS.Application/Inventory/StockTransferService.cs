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

/// <summary>Inter-warehouse stock movement vouchers. A transfer is created as
/// a Draft with its "ST-{serial}-{fiscal}" number stamped and moves nothing;
/// lines can only be added while what's being transferred is actually on hand
/// at the source (checked again on the receiver's Confirm). The sender posts
/// it to InTransit (lines and header freeze, still nothing moves); only the
/// receiver's Confirm actually transfers stock — one TransferOut row at the
/// source warehouse and one TransferIn row at the destination per line, after
/// re-checking the source has enough on hand. A Draft or InTransit transfer
/// can be Cancelled without touching stock.</summary>
public class StockTransferService : IStockTransferService
{
    private readonly MasterPosDbContext _db;
    private readonly ICurrentUserContext _currentUser;
    private readonly IAuditLogger _auditLogger;

    public StockTransferService(MasterPosDbContext db, ICurrentUserContext currentUser, IAuditLogger auditLogger)
    {
        _db = db;
        _currentUser = currentUser;
        _auditLogger = auditLogger;
    }

    public async Task<NextStockTransferNumberDto> GetNextNumberAsync(DateOnly transferDate, CancellationToken ct = default)
    {
        var fy = await FiscalYearResolver.ResolveAsync(_db, _currentUser.CompanyId, transferDate, ct);
        var counter = await ResolveCounterAsync(fy, ct);
        var serial = counter.LastSerial + 1;
        return new NextStockTransferNumberDto($"ST-{serial}-{fy.Label}", serial, fy.Label);
    }

    public async Task<StockTransferDto> CreateAsync(CreateStockTransferRequest request, CancellationToken ct = default)
    {
        var branchId = _currentUser.BranchId
            ?? throw new AppException("Your account has no default branch assigned.");

        var (from, to) = await ValidateWarehousePairAsync(request.FromWarehouseId, request.ToWarehouseId, ct);

        var fiscalYear = await FiscalYearResolver.ResolveAsync(
            _db, _currentUser.CompanyId, request.TransferDate, ct);

        var transfer = new StockTransfer
        {
            CompanyId = _currentUser.CompanyId,
            BranchId = branchId,
            TransferNumber = await GenerateNumberAsync(fiscalYear, ct),
            FromWarehouseId = from.Id,
            ToWarehouseId = to.Id,
            TransferDate = request.TransferDate,
            TransferDateBs = ValidateBsDate(request.TransferDateBs),
            Narration = request.Narration,
            Status = StockTransferStatus.Draft,
            FiscalYearId = fiscalYear.Id,
        };
        _db.StockTransfers.Add(transfer);
        await _db.SaveChangesAsync(ct);
        await _auditLogger.LogAsync("Created", "Inventory.StockTransfers", transfer.Id,
            $"created draft transfer {transfer.TransferNumber}", ct);

        return ToDto(await GetOwnedAsync(transfer.Id, ct));
    }

    public async Task<StockTransferDto> UpdateHeaderAsync(Guid id, UpdateStockTransferHeaderRequest request, CancellationToken ct = default)
    {
        var transfer = await GetOwnedAsync(id, ct);
        EnsureDraft(transfer);

        var (from, to) = await ValidateWarehousePairAsync(request.FromWarehouseId, request.ToWarehouseId, ct);

        transfer.FromWarehouseId = from.Id;
        transfer.ToWarehouseId = to.Id;
        transfer.TransferDate = request.TransferDate;
        transfer.TransferDateBs = ValidateBsDate(request.TransferDateBs);
        transfer.Narration = request.Narration;
        await _db.SaveChangesAsync(ct);
        return ToDto(await GetOwnedAsync(id, ct));
    }

    public async Task<StockTransferDto> AddLineAsync(Guid id, AddStockTransferLineRequest request, CancellationToken ct = default)
    {
        var transfer = await GetOwnedAsync(id, ct);
        EnsureDraft(transfer);
        if (request.Quantity <= 0)
            throw new AppException("Quantity must be greater than zero.");

        var product = await ValidateStockableProductAsync(request.ProductId, ct);
        await ValidateUnitForProductAsync(product, request.UnitId, ct);

        await EnsureLineFitsAsync(transfer, product, request.UnitId, request.Quantity, null, ct);

        _db.StockTransferLines.Add(new StockTransferLine
        {
            Id = Guid.NewGuid(),
            StockTransferId = transfer.Id,
            ProductId = product.Id,
            UnitId = request.UnitId,
            Quantity = request.Quantity,
        });
        await _db.SaveChangesAsync(ct);
        return ToDto(await GetOwnedAsync(id, ct));
    }

    public async Task<StockTransferDto> UpdateLineAsync(Guid id, Guid lineId, UpdateStockTransferLineRequest request, CancellationToken ct = default)
    {
        var transfer = await GetOwnedAsync(id, ct);
        EnsureDraft(transfer);
        if (request.Quantity <= 0)
            throw new AppException("Quantity must be greater than zero.");

        var line = transfer.Lines.FirstOrDefault(l => l.Id == lineId)
            ?? throw new AppException("Transfer line not found.");
        var product = await ValidateStockableProductAsync(line.ProductId, ct);
        await ValidateUnitForProductAsync(product, request.UnitId, ct);

        await EnsureLineFitsAsync(transfer, product, request.UnitId, request.Quantity, line.Id, ct);

        line.UnitId = request.UnitId;
        line.Quantity = request.Quantity;
        await _db.SaveChangesAsync(ct);
        return ToDto(await GetOwnedAsync(id, ct));
    }

    public async Task<StockTransferDto> RemoveLineAsync(Guid id, Guid lineId, CancellationToken ct = default)
    {
        var transfer = await GetOwnedAsync(id, ct);
        EnsureDraft(transfer);

        var line = transfer.Lines.FirstOrDefault(l => l.Id == lineId)
            ?? throw new AppException("Transfer line not found.");
        _db.StockTransferLines.Remove(line);
        await _db.SaveChangesAsync(ct);
        return ToDto(await GetOwnedAsync(id, ct));
    }

    public async Task<StockTransferDto> GetAsync(Guid id, CancellationToken ct = default)
        => ToDto(await GetOwnedAsync(id, ct));

    public async Task<IReadOnlyList<StockTransferDto>> ListAsync(string? status = null, CancellationToken ct = default)
    {
        var query = _db.StockTransfers
            .Include(t => t.FromWarehouse)
            .Include(t => t.ToWarehouse)
            .Include(t => t.Lines).ThenInclude(l => l.Product)
            .Include(t => t.Lines).ThenInclude(l => l.Unit)
            .Where(t => t.CompanyId == _currentUser.CompanyId && !t.IsDeleted)
            .ForActiveBranch(_currentUser.BranchId, t => t.BranchId);

        if (!string.IsNullOrWhiteSpace(status))
        {
            if (!Enum.TryParse<StockTransferStatus>(status, ignoreCase: true, out var parsed))
                throw new AppException($"Unknown status '{status}'.");
            query = query.Where(t => t.Status == parsed);
        }

        var transfers = await query.OrderByDescending(t => t.TransferDate).ThenByDescending(t => t.CreatedAtUtc).ToListAsync(ct);
        return transfers.Select(ToDto).ToList();
    }

    /// <summary>The sender submits the voucher: Draft → InTransit. Lines and
    /// header freeze here, but stock still doesn't move — that only happens
    /// when the receiving warehouse confirms.</summary>
    public async Task<StockTransferDto> PostAsync(Guid id, CancellationToken ct = default)
    {
        var transfer = await GetOwnedAsync(id, ct);
        EnsureNotFinal(transfer);
        if (transfer.Status == StockTransferStatus.InTransit)
            throw new AppException($"Transfer {transfer.TransferNumber} is already InTransit, awaiting the receiver's confirmation.");
        if (transfer.Lines.Count == 0)
            throw new AppException("Add at least one item before sending.");

        transfer.Status = StockTransferStatus.InTransit;
        await _db.SaveChangesAsync(ct);
        await _auditLogger.LogAsync("Sent", "Inventory.StockTransfers", transfer.Id,
            $"sent transfer {transfer.TransferNumber} from '{transfer.FromWarehouse.Name}' awaiting receiver confirmation", ct);
        return ToDto(await GetOwnedAsync(id, ct));
    }

    /// <summary>The receiving warehouse confirms the transfer: InTransit → Completed.
    /// Only this step moves stock — a TransferOut row at the source and a
    /// TransferIn row at the destination for every line — and it refuses to
    /// complete while the source warehouse can't cover the quantity.</summary>
    public async Task<StockTransferDto> ConfirmAsync(Guid id, CancellationToken ct = default)
    {
        var transfer = await GetOwnedAsync(id, ct);
        if (transfer.Status != StockTransferStatus.InTransit)
            throw new AppException($"This transfer is {transfer.Status} — only an InTransit transfer can be confirmed by the receiver.");

        await EnsureAvailableStockAsync(transfer, ct);

        foreach (var line in transfer.Lines)
        {
            var baseQty = ConvertToBaseUnit(line.Product, line.UnitId, line.Quantity);
            _db.StockLedgerEntries.Add(new StockLedgerEntry
            {
                CompanyId = _currentUser.CompanyId,
                WarehouseId = transfer.FromWarehouseId,
                ProductId = line.ProductId,
                MovementDate = transfer.TransferDate,
                QuantityOut = baseQty,
                ReferenceType = StockReferenceType.TransferOut,
                ReferenceId = transfer.Id,
                CreatedByUserId = _currentUser.UserId,
            });
            _db.StockLedgerEntries.Add(new StockLedgerEntry
            {
                CompanyId = _currentUser.CompanyId,
                WarehouseId = transfer.ToWarehouseId,
                ProductId = line.ProductId,
                MovementDate = transfer.TransferDate,
                QuantityIn = baseQty,
                ReferenceType = StockReferenceType.TransferIn,
                ReferenceId = transfer.Id,
                CreatedByUserId = _currentUser.UserId,
            });
        }

        transfer.Status = StockTransferStatus.Completed;
        await _db.SaveChangesAsync(ct);
        await _auditLogger.LogAsync("Confirmed", "Inventory.StockTransfers", transfer.Id,
            $"confirmed transfer {transfer.TransferNumber} from '{transfer.FromWarehouse.Name}' to '{transfer.ToWarehouse.Name}'", ct);
        return ToDto(await GetOwnedAsync(id, ct));
    }

    public async Task<StockTransferDto> CancelAsync(Guid id, CancellationToken ct = default)
    {
        var transfer = await GetOwnedAsync(id, ct);
        EnsureNotFinal(transfer);

        transfer.Status = StockTransferStatus.Cancelled;
        await _db.SaveChangesAsync(ct);
        await _auditLogger.LogAsync("Cancelled", "Inventory.StockTransfers", transfer.Id,
            $"cancelled transfer {transfer.TransferNumber}", ct);
        return ToDto(await GetOwnedAsync(id, ct));
    }

    /// <summary>Rejects a line that would send more of a product than the source
    /// warehouse holds, counting other lines already on this voucher for the same
    /// product (and excluding the line being edited). Quantities are compared in
    /// the product's base unit.</summary>
    private async Task EnsureLineFitsAsync(StockTransfer transfer, Product product, Guid unitId, decimal qty,
        Guid? excludeLineId, CancellationToken ct)
    {
        var available = await GetBalanceAsync(product.Id, transfer.FromWarehouseId, ct);
        var alreadyOnTransfer = transfer.Lines
            .Where(l => l.ProductId == product.Id && l.Id != excludeLineId)
            .Sum(l => ConvertToBaseUnit(product, l.UnitId, l.Quantity));
        var requested = ConvertToBaseUnit(product, unitId, qty);
        var remaining = available - alreadyOnTransfer;

        if (remaining <= 0)
            throw new AppException(
                $"'{product.Name}' has no stock left at '{transfer.FromWarehouse.Name}' to transfer — " +
                (alreadyOnTransfer > 0 ? $"{alreadyOnTransfer:0.###} is already on this voucher. " : "nothing is available."));

        if (requested > remaining)
            throw new AppException(
                $"'{product.Name}' only has {remaining:0.###} available at '{transfer.FromWarehouse.Name}' — can't transfer {requested:0.###}.");
    }

    private async Task EnsureAvailableStockAsync(StockTransfer transfer, CancellationToken ct)
    {
        foreach (var group in transfer.Lines.GroupBy(l => l.Product))
        {
            var product = group.Key;
            var requiredBase = group.Sum(l => ConvertToBaseUnit(product, l.UnitId, l.Quantity));
            var available = await GetBalanceAsync(product.Id, transfer.FromWarehouseId, ct);

            if (requiredBase > available)
                throw new AppException(
                    $"'{product.Name}' only has {available:0.###} available at " +
                    $"'{transfer.FromWarehouse.Name}' — can't transfer {requiredBase:0.###}.");
        }
    }

    private async Task<decimal> GetBalanceAsync(Guid productId, Guid warehouseId, CancellationToken ct)
        => await _db.StockLedgerEntries
            .Where(e => e.CompanyId == _currentUser.CompanyId
                && e.ProductId == productId && e.WarehouseId == warehouseId)
            .SumAsync(e => (decimal?)(e.QuantityIn - e.QuantityOut), ct) ?? 0m;

    private async Task<(Warehouse From, Warehouse To)> ValidateWarehousePairAsync(Guid fromId, Guid toId, CancellationToken ct)
    {
        if (fromId == toId)
            throw new AppException("Source and destination warehouse must be different.");
        var from = await _db.Warehouses.SingleOrDefaultAsync(
            w => w.Id == fromId && w.CompanyId == _currentUser.CompanyId && !w.IsDeleted, ct)
            ?? throw new AppException("The source warehouse does not exist.");
        var to = await _db.Warehouses.SingleOrDefaultAsync(
            w => w.Id == toId && w.CompanyId == _currentUser.CompanyId && !w.IsDeleted, ct)
            ?? throw new AppException("The destination warehouse does not exist.");
        return (from, to);
    }

    private async Task<Product> ValidateStockableProductAsync(Guid productId, CancellationToken ct)
    {
        var product = await _db.Products
            .Include(p => p.UnitConversions)
            .SingleOrDefaultAsync(
                p => p.Id == productId && p.CompanyId == _currentUser.CompanyId && !p.IsDeleted, ct)
            ?? throw new AppException("The selected product does not exist.");
        if (product.ProductType is ProductType.Service or ProductType.Consumable)
            throw new AppException($"'{product.Name}' is a {product.ProductType} product — it doesn't hold its own stock.");
        return product;
    }

    private async Task ValidateUnitForProductAsync(Product product, Guid unitId, CancellationToken ct)
    {
        if (unitId == product.UnitId)
            return;
        var hasConversion = await _db.ProductUnitConversions
            .AnyAsync(c => c.ProductId == product.Id && c.UnitId == unitId, ct);
        if (!hasConversion)
            throw new AppException($"'{product.Name}' isn't transferred in that unit — add the unit conversion on the product master first.");
    }

    /// <summary>Converts a bulk-unit quantity into the product's base unit using
    /// its own conversion table (Factor = how many base units equal one
    /// converted unit). Passes through unchanged without one.</summary>
    private static decimal ConvertToBaseUnit(Product product, Guid unitId, decimal qty)
    {
        if (unitId == product.UnitId)
            return qty;
        var conversion = product.UnitConversions.FirstOrDefault(c => c.UnitId == unitId);
        return conversion is null ? qty : qty * conversion.Factor;
    }

    private static void EnsureDraft(StockTransfer transfer)
    {
        if (transfer.Status != StockTransferStatus.Draft)
            throw new AppException($"Transfer {transfer.TransferNumber} is {transfer.Status} and can no longer be edited.");
    }

    private static void EnsureNotFinal(StockTransfer transfer)
    {
        if (transfer.Status is StockTransferStatus.Completed or StockTransferStatus.Cancelled)
            throw new AppException($"Transfer {transfer.TransferNumber} is {transfer.Status} and can no longer be changed.");
    }

    /// <summary>Finds (or creates on demand) the per-company, per-fiscal-year "ST"
    /// serial counter and repairs it first whenever it has drifted behind the
    /// highest transfer serial actually on file. Healing stays inside the one
    /// fiscal year so the next year's first transfer still starts at "ST-1".</summary>
    private async Task<BillSerialCounter> ResolveCounterAsync(FiscalYear fy, CancellationToken ct)
    {
        var companyId = _currentUser.CompanyId;
        var counter = await _db.BillSerialCounters
            .SingleOrDefaultAsync(c => c.CompanyId == companyId && c.Key == "ST" && c.FiscalYearId == fy.Id && !c.IsDeleted, ct);
        if (counter is null)
        {
            counter = new BillSerialCounter { CompanyId = companyId, Key = "ST", FiscalYearId = fy.Id, LastSerial = 0 };
            _db.BillSerialCounters.Add(counter);
            await _db.SaveChangesAsync(ct);
        }

        var existing = await _db.StockTransfers
            .Where(t => t.CompanyId == companyId && !t.IsDeleted && t.TransferNumber.StartsWith("ST-")
                && (t.FiscalYearId == fy.Id
                    || (t.FiscalYearId == null && t.TransferDate >= fy.StartDate && t.TransferDate <= fy.EndDate)))
            .Select(t => t.TransferNumber)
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

    /// <summary>Parses "ST-3-83/84" down to its serial.</summary>
    private static int ParseSerial(string transferNumber)
    {
        var m = Regex.Match(transferNumber, @"^ST-(\d+)(?:-\d{2}/\d{2})?$");
        return m.Success && int.TryParse(m.Groups[1].Value, out var serial) ? serial : 0;
    }

    /// <summary>Advances the per-company, per-fiscal-year "ST" serial counter
    /// and returns the next transfer number ("ST-3-83/84"). The number is
    /// stamped when the draft is created so a saved transfer always carries its
    /// final number.</summary>
    private async Task<string> GenerateNumberAsync(FiscalYear fy, CancellationToken ct)
    {
        var counter = await ResolveCounterAsync(fy, ct);
        counter.LastSerial += 1;
        await _db.SaveChangesAsync(ct);
        return $"ST-{counter.LastSerial}-{fy.Label}";
    }

    private static string? ValidateBsDate(string? transferDateBs)
    {
        if (string.IsNullOrWhiteSpace(transferDateBs))
            return null;
        var trimmed = transferDateBs.Trim();
        if (!Regex.IsMatch(trimmed, @"^\d{4}/\d{2}/\d{2}$"))
            throw new AppException("Transfer date (Nepali) must be in yyyy/MM/dd format.");
        return trimmed;
    }

    private async Task<StockTransfer> GetOwnedAsync(Guid id, CancellationToken ct)
    {
        var transfer = await _db.StockTransfers
            .Include(t => t.FromWarehouse)
            .Include(t => t.ToWarehouse)
            .Include(t => t.Lines).ThenInclude(l => l.Product).ThenInclude(p => p.UnitConversions)
            .Include(t => t.Lines).ThenInclude(l => l.Unit)
            .SingleOrDefaultAsync(t => t.Id == id && t.CompanyId == _currentUser.CompanyId && !t.IsDeleted, ct);
        return transfer ?? throw new AppException("Stock transfer not found.");
    }

    private static StockTransferDto ToDto(StockTransfer t) => new(
        t.Id, t.TransferNumber,
        t.FromWarehouseId, t.FromWarehouse.Name,
        t.ToWarehouseId, t.ToWarehouse.Name,
        t.TransferDate, t.TransferDateBs, t.Narration, t.Status.ToString(),
        t.Lines.Select(l => new StockTransferLineDto(
            l.Id, l.ProductId, l.Product.Name, l.UnitId, l.Unit.Name ?? string.Empty, l.Quantity)).ToList());
}