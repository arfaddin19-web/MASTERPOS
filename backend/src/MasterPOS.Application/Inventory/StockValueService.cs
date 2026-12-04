using MasterPOS.Application.Common;
using MasterPOS.Domain.Inventory;
using MasterPOS.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace MasterPOS.Application.Inventory;

/// <summary>The FIFO engine behind Stock in Hand's value (see
/// <see cref="IStockValueService"/> for the contract).
///
/// The rule that keeps everything honest: the journal never computes a
/// stock value on its own — it asks this service and books exactly what the
/// layers did. Purchase debits Stock in Hand for what the receipt created,
/// a sale credits it for what the oldest layers gave up, and the reported
/// stock value is the same sum. Where the two could disagree (a price
/// changed between receipt and return), the difference is posted explicitly
/// rather than silently absorbed.</summary>
public class StockValueService : IStockValueService
{
    private readonly MasterPosDbContext _db;
    private readonly ICurrentUserContext _currentUser;

    public StockValueService(MasterPosDbContext db, ICurrentUserContext currentUser)
    {
        _db = db;
        _currentUser = currentUser;
    }

    public async Task<decimal> ReceiveAsync(
        Guid warehouseId, Guid productId, decimal quantity, decimal unitCost,
        string referenceType, Guid referenceId, CancellationToken ct = default)
    {
        if (quantity <= 0m || unitCost < 0m) return 0m;

        _db.StockValueLayers.Add(new StockValueLayer
        {
            CompanyId = _currentUser.CompanyId,
            WarehouseId = warehouseId,
            ProductId = productId,
            Quantity = quantity,
            QuantityRemaining = quantity,
            UnitCost = unitCost,
            ReferenceType = referenceType,
            ReferenceId = referenceId,
            CreatedByUserId = _currentUser.UserId,
        });
        await _db.SaveChangesAsync(ct);
        return Math.Round(quantity * unitCost, 2);
    }

    public async Task<decimal> ConsumeAsync(
        Guid warehouseId, Guid productId, decimal quantity,
        string referenceType, Guid referenceId, CancellationToken ct = default)
    {
        if (quantity <= 0m) return 0m;
        _ = referenceType; _ = referenceId; // consumption only shrinks layers

        var layers = await _db.StockValueLayers
            .Where(l => l.CompanyId == _currentUser.CompanyId
                         && l.WarehouseId == warehouseId
                         && l.ProductId == productId
                         && l.QuantityRemaining > 0m)
            .OrderBy(l => l.CreatedAtUtc)
            .ThenBy(l => l.Id)
            .ToListAsync(ct);

        decimal value = 0m;
        var left = quantity;
        foreach (var layer in layers)
        {
            if (left <= 0m) break;
            var take = Math.Min(layer.QuantityRemaining, left);
            layer.QuantityRemaining = Math.Round(layer.QuantityRemaining - take, 3);
            value += take * layer.UnitCost;
            left = Math.Round(left - take, 3);
        }

        if (left > 0m)
        {
            // Fallback (decision 11/26/2026): units the layers never covered —
            // stock that predates the perpetual cutover, or a quantity that
            // arrived without a valuation. Cost them at the product's current
            // PurchasePrice: never zero, never negative.
            var purchasePrice = await _db.Products
                .Where(p => p.Id == productId && p.CompanyId == _currentUser.CompanyId)
                .Select(p => p.PurchasePrice)
                .FirstOrDefaultAsync(ct);
            value += left * purchasePrice;
        }

        await _db.SaveChangesAsync(ct);
        return Math.Round(value, 2);
    }

    public async Task<decimal> NextCostAsync(Guid warehouseId, Guid productId, CancellationToken ct = default)
    {
        var oldest = await _db.StockValueLayers
            .Where(l => l.CompanyId == _currentUser.CompanyId
                         && l.WarehouseId == warehouseId
                         && l.ProductId == productId
                         && l.QuantityRemaining > 0m)
            .OrderBy(l => l.CreatedAtUtc)
            .ThenBy(l => l.Id)
            .Select(l => l.UnitCost)
            .FirstOrDefaultAsync(ct);

        if (oldest != 0m) return oldest;

        var purchasePrice = await _db.Products
            .Where(p => p.Id == productId && p.CompanyId == _currentUser.CompanyId)
            .Select(p => p.PurchasePrice)
            .FirstOrDefaultAsync(ct);
        if (purchasePrice == 0m)
            throw new AppException("This product has no cost on file — set its purchase price before it can be valued.");
        return purchasePrice;
    }

    public async Task<decimal> ValueAsync(Guid? warehouseId = null, Guid? productId = null, CancellationToken ct = default)
    {
        var query = _db.StockValueLayers
            .Where(l => l.CompanyId == _currentUser.CompanyId && l.QuantityRemaining > 0m);
        if (warehouseId is { } w) query = query.Where(l => l.WarehouseId == w);
        if (productId is { } p) query = query.Where(l => l.ProductId == p);

        var value = await query.SumAsync(l => (decimal?)(l.QuantityRemaining * l.UnitCost), ct) ?? 0m;
        return Math.Round(value, 2);
    }

    public async Task<(decimal Value, decimal UnitCost)> ValuationForAsync(
        Guid productId, Guid warehouseId, decimal quantity, CancellationToken ct = default)
    {
        // FIFO first: what this warehouse's open layers are worth.
        var layerValue = await _db.StockValueLayers
            .Where(l => l.CompanyId == _currentUser.CompanyId
                         && l.ProductId == productId
                         && l.WarehouseId == warehouseId
                         && l.QuantityRemaining > 0m)
            .SumAsync(l => (decimal?)(l.QuantityRemaining * l.UnitCost), ct) ?? 0m;

        if (layerValue > 0m)
            return (Math.Round(layerValue, 2), quantity != 0 ? Math.Round(layerValue / quantity, 4) : 0m);

        // Fallback for stock that predates the perpetual cutover: price × qty.
        var purchasePrice = await _db.Products
            .Where(p => p.Id == productId && p.CompanyId == _currentUser.CompanyId)
            .Select(p => p.PurchasePrice)
            .FirstOrDefaultAsync(ct);
        return (Math.Round(quantity * purchasePrice, 2), purchasePrice);
    }
}
