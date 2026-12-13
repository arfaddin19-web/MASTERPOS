using MasterPOS.Application.Common;
using MasterPOS.Domain.Common;
using MasterPOS.Domain.Inventory;
using MasterPOS.Domain.Purchase;
using MasterPOS.Domain.Sales;
using MasterPOS.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace MasterPOS.Application.Inventory;

public class StockReportService : IStockReportService
{
    private readonly MasterPosDbContext _db;
    private readonly ICurrentUserContext _currentUser;
    private readonly IStockValueService _stockValue;

    public StockReportService(MasterPosDbContext db, ICurrentUserContext currentUser, IStockValueService stockValue)
    {
        _db = db;
        _currentUser = currentUser;
        _stockValue = stockValue;
    }

    /// <summary>Branch scope for a "whole company" stock query: with an active
    /// branch selected, "all warehouses" means THAT branch's warehouses, so
    /// stock reports follow the switcher instead of showing every location's
    /// goods. An explicit warehouse filter already narrows the query, and a
    /// null branch (no switcher header, no login default) leaves it untouched —
    /// single-branch installs behave exactly as before.</summary>
    private async Task<IQueryable<StockLedgerEntry>> ScopeToBranchAsync(
        IQueryable<StockLedgerEntry> query, Guid? warehouseId, CancellationToken ct)
    {
        if (warehouseId is not null || _currentUser.BranchId is not { } branchId) return query;
        var warehouseIds = await _db.Warehouses
            .Where(w => w.BranchId == branchId)
            .Select(w => w.Id)
            .ToListAsync(ct);
        return query.Where(e => warehouseIds.Contains(e.WarehouseId));
    }

    public async Task<IReadOnlyList<StockLedgerEntryDto>> GetLedgerAsync(
        Guid? productId = null, Guid? warehouseId = null,
        DateOnly? fromDate = null, DateOnly? toDate = null, CancellationToken ct = default)
    {
        // The running balance is a per-product concept (its on-hand across all warehouses),
        // so it can only be computed correctly against the product's *entire* history — filtering
        // by date range happens after that running total is built, not before (a fromDate filter
        // must not reset the balance to zero at an arbitrary point). When a warehouse filter is
        // applied that equals the per-warehouse balance, because the rows are already scoped to it.
        var query = _db.StockLedgerEntries
            .Include(e => e.Product)
            .Include(e => e.Warehouse)
            .Where(e => e.CompanyId == _currentUser.CompanyId);

        if (productId is { } p) query = query.Where(e => e.ProductId == p);
        if (warehouseId is { } w) query = query.Where(e => e.WarehouseId == w);
        query = await ScopeToBranchAsync(query, warehouseId, ct);

        var entries = await query
            .OrderBy(e => e.ProductId)
            .ThenBy(e => e.MovementDate).ThenBy(e => e.CreatedAtUtc).ThenBy(e => e.WarehouseId)
            .ToListAsync(ct);

        // Batch-load the source documents (bill/voucher numbers, parties,
        // per-product rate & amount) for every referenced ledger entry.
        var refIds = entries.Select(e => e.ReferenceId).Distinct().ToList();
        var purchases = new Dictionary<Guid, PurchaseInvoice>();
        var orders = new Dictionary<Guid, Order>();
        var returns = new Dictionary<Guid, PurchaseReturn>();
        var salesReturns = new Dictionary<Guid, SalesReturn>();
        var adjustments = new Dictionary<Guid, StockAdjustment>();
        var transfers = new Dictionary<Guid, StockTransfer>();
        var openings = new Dictionary<Guid, OpeningStock>();
        var settlements = new Dictionary<Guid, StockSettlement>();

        if (refIds.Count > 0)
        {
            purchases = await _db.PurchaseInvoices
                .Where(i => i.CompanyId == _currentUser.CompanyId && refIds.Contains(i.Id))
                .Include(i => i.Supplier).Include(i => i.Lines)
                .ToDictionaryAsync(i => i.Id, ct);
            orders = await _db.Orders
                .Where(o => o.CompanyId == _currentUser.CompanyId && refIds.Contains(o.Id))
                .Include(o => o.Customer).Include(o => o.Lines)
                .ToDictionaryAsync(o => o.Id, ct);
            returns = await _db.PurchaseReturns
                .Where(r => r.CompanyId == _currentUser.CompanyId && refIds.Contains(r.Id))
                .Include(r => r.Supplier).Include(r => r.Lines)
                .ToDictionaryAsync(r => r.Id, ct);
            salesReturns = await _db.SalesReturns
                .Where(r => r.CompanyId == _currentUser.CompanyId && refIds.Contains(r.Id))
                .Include(r => r.Lines)
                .ToDictionaryAsync(r => r.Id, ct);
            adjustments = await _db.StockAdjustments
                .Where(a => a.CompanyId == _currentUser.CompanyId && refIds.Contains(a.Id))
                .ToDictionaryAsync(a => a.Id, ct);
            transfers = await _db.StockTransfers
                .Where(t => t.CompanyId == _currentUser.CompanyId && refIds.Contains(t.Id))
                .Include(t => t.FromWarehouse).Include(t => t.ToWarehouse)
                .ToDictionaryAsync(t => t.Id, ct);
            openings = await _db.OpeningStocks
                .Where(o => o.CompanyId == _currentUser.CompanyId && refIds.Contains(o.Id))
                .Include(o => o.Lines)
                .ToDictionaryAsync(o => o.Id, ct);
            // No Include: only SettlementNumber is read from these -- a write-off
            // has no priced lines, so unlike the other sources there is nothing
            // per-product to join on.
            settlements = await _db.StockSettlements
                .Where(s => s.CompanyId == _currentUser.CompanyId && refIds.Contains(s.Id))
                .ToDictionaryAsync(s => s.Id, ct);
        }

        (string? No, string? Party, decimal Rate, decimal Amount) Meta(StockLedgerEntry e)
        {
            switch (e.ReferenceType)
            {
                case StockReferenceType.PurchaseInvoice when purchases.TryGetValue(e.ReferenceId, out var pi):
                {
                    var line = pi.Lines.FirstOrDefault(l => l.ProductId == e.ProductId);
                    return (pi.InvoiceNumber, pi.Supplier.Name, line?.Rate ?? 0m, line?.LineAmount ?? 0m);
                }
                case StockReferenceType.PurchaseReturn when returns.TryGetValue(e.ReferenceId, out var pr):
                {
                    var line = pr.Lines.FirstOrDefault(l => l.ProductId == e.ProductId);
                    return (pr.ReturnNumber, pr.Supplier.Name, line?.Rate ?? 0m, line?.LineAmount ?? 0m);
                }
                case StockReferenceType.SalesReturn when salesReturns.TryGetValue(e.ReferenceId, out var sr):
                {
                    var line = sr.Lines.FirstOrDefault(l => l.ProductId == e.ProductId);
                    return (sr.CreditNoteNumber, sr.CustomerName, line?.UnitPrice ?? e.Product.PurchasePrice, line?.LineTotalAmount ?? 0m);
                }
                case StockReferenceType.Order when orders.TryGetValue(e.ReferenceId, out var o):
                {
                    var line = o.Lines.FirstOrDefault(l => l.ProductId == e.ProductId);
                    // A recipe sale deducts its BOM components, so the ledger
                    // product often won't appear on the order line — fall back
                    // to purchase price so rate/amount stay populated.
                    var rate = line?.UnitPrice > 0 ? line.UnitPrice : e.Product.PurchasePrice;
                    var amount = line is { } ln && ln.LineTotalAmount > 0
                        ? ln.LineTotalAmount
                        : rate * Math.Max(e.QuantityIn, e.QuantityOut);
                    return (o.BillNo ?? o.OrderNumber, o.Customer?.Name, rate, amount);
                }
                case StockReferenceType.Adjustment when adjustments.TryGetValue(e.ReferenceId, out var a):
                {
                    var rate = e.Product.PurchasePrice;
                    return (a.AdjustmentNumber, null, rate, rate * Math.Max(e.QuantityIn, e.QuantityOut));
                }
                case StockReferenceType.TransferOut when transfers.TryGetValue(e.ReferenceId, out var st):
                case StockReferenceType.TransferIn when transfers.TryGetValue(e.ReferenceId, out st):
                {
                    var rate = e.Product.PurchasePrice;
                    return (st.TransferNumber, $"{st.FromWarehouse.Name} → {st.ToWarehouse.Name}", rate, rate * Math.Max(e.QuantityIn, e.QuantityOut));
                }
                case StockReferenceType.OpeningStock when openings.TryGetValue(e.ReferenceId, out var os):
                {
                    var line = os.Lines.FirstOrDefault(l => l.ProductId == e.ProductId);
                    var rate = line?.UnitCost ?? e.Product.PurchasePrice;
                    return (os.VoucherNumber, null, rate, rate * e.QuantityIn);
                }
                case StockReferenceType.Settlement when settlements.TryGetValue(e.ReferenceId, out var ss):
                {
                    // Without this case a write-off fell through to `default` and
                    // the ledger showed no document number at all (Coffee Beans,
                    // settlement SS-1-83/84: the row rendered with a dash) and a
                    // zero rate. A settlement carries no price of its own, so
                    // value it at the item's purchase price exactly like an
                    // Adjustment does -- there is no party either.
                    var rate = e.Product.PurchasePrice;
                    return (ss.SettlementNumber, null, rate, rate * Math.Max(e.QuantityIn, e.QuantityOut));
                }
                default:
                    return (null, null, 0m, 0m);
            }
        }

        var result = new List<StockLedgerEntryDto>();
        var running = new Dictionary<Guid, decimal>();
        foreach (var e in entries)
        {
            // Keyed per product (not per product+warehouse): the ledger's "closing balance"
            // for an item is its total on-hand across all warehouses. When a warehouse filter
            // is applied the rows are already scoped to it, so the two keys coincide.
            var balance = running.GetValueOrDefault(e.ProductId) + e.QuantityIn - e.QuantityOut;
            running[e.ProductId] = balance;

            if (fromDate is { } from && e.MovementDate < from) continue;
            if (toDate is { } to && e.MovementDate > to) continue;

            var meta = Meta(e);
            result.Add(new StockLedgerEntryDto(
                e.Id, e.MovementDate, e.ProductId, e.Product.Name, e.WarehouseId, e.Warehouse.Name,
                e.QuantityIn, e.QuantityOut, balance, e.ReferenceType.ToString(), e.ReferenceId,
                meta.No, meta.Party, meta.Rate, meta.Amount));
        }

        return result.OrderBy(r => r.MovementDate).ToList();
    }

    public async Task<IReadOnlyList<StockBalanceDto>> GetBalancesAsync(Guid? warehouseId = null, CancellationToken ct = default)
    {
        var query = _db.StockLedgerEntries.Where(e => e.CompanyId == _currentUser.CompanyId);
        if (warehouseId is { } w) query = query.Where(e => e.WarehouseId == w);
        query = await ScopeToBranchAsync(query, warehouseId, ct);

        var grouped = await query
            .GroupBy(e => new { e.ProductId, e.WarehouseId })
            .Select(g => new
            {
                g.Key.ProductId,
                g.Key.WarehouseId,
                Balance = g.Sum(e => e.QuantityIn) - g.Sum(e => e.QuantityOut),
            })
            .ToListAsync(ct);

        if (grouped.Count == 0) return Array.Empty<StockBalanceDto>();

        var productIds = grouped.Select(g => g.ProductId).Distinct().ToList();
        var warehouseIds = grouped.Select(g => g.WarehouseId).Distinct().ToList();
        var products = await _db.Products.Where(p => productIds.Contains(p.Id)).ToDictionaryAsync(p => p.Id, ct);
        var warehouses = await _db.Warehouses.Where(w => warehouseIds.Contains(w.Id)).ToDictionaryAsync(w => w.Id, ct);

        return grouped
            .Where(g => g.Balance != 0)
            .Select(g => new StockBalanceDto(
                g.ProductId, products[g.ProductId].Name,
                g.WarehouseId, warehouses[g.WarehouseId].Name, g.Balance))
            .OrderBy(b => b.ProductName).ToList();
    }

    public async Task<IReadOnlyList<StockSummaryRowDto>> GetStockSummaryAsync(
        DateOnly fromDate, DateOnly toDate, Guid? warehouseId = null, Guid? productId = null, CancellationToken ct = default)
    {
        var query = _db.StockLedgerEntries.Where(e => e.CompanyId == _currentUser.CompanyId);
        if (warehouseId is { } w) query = query.Where(e => e.WarehouseId == w);
        // The report's Item filter must reach the data: without this the picker
        // silently returned every item regardless of the selection.
        if (productId is { } p) query = query.Where(e => e.ProductId == p);
        query = await ScopeToBranchAsync(query, warehouseId, ct);

        // Opening is the accumulated balance strictly before fromDate; In/Out cover the period.
        var grouped = await query
            .GroupBy(e => new { e.ProductId, e.WarehouseId })
            .Select(g => new
            {
                g.Key.ProductId,
                g.Key.WarehouseId,
                Opening = g.Sum(e => e.MovementDate < fromDate ? e.QuantityIn - e.QuantityOut : 0m),
                StockIn = g.Sum(e => e.MovementDate >= fromDate && e.MovementDate <= toDate ? e.QuantityIn : 0m),
                StockOut = g.Sum(e => e.MovementDate >= fromDate && e.MovementDate <= toDate ? e.QuantityOut : 0m),
            })
            .ToListAsync(ct);

        var rows = grouped
            .Where(g => g.Opening != 0 || g.StockIn != 0 || g.StockOut != 0)
            .Select(g => new
            {
                g.ProductId,
                g.WarehouseId,
                g.Opening,
                g.StockIn,
                g.StockOut,
                Balance = g.Opening + g.StockIn - g.StockOut,
            })
            .Where(g => g.Balance != 0 || g.StockIn != 0 || g.StockOut != 0)
            .ToList();
        if (rows.Count == 0) return Array.Empty<StockSummaryRowDto>();

        // Per-row detail: how much of the period's Stock In / Stock Out came from
        // each reference type (purchase, sales, adjustment, transfer, ...).
        var breakdownQuery = _db.StockLedgerEntries.Where(e =>
            e.CompanyId == _currentUser.CompanyId
            && e.MovementDate >= fromDate && e.MovementDate <= toDate);
        if (warehouseId is { } bw) breakdownQuery = breakdownQuery.Where(e => e.WarehouseId == bw);
        if (productId is { } bp) breakdownQuery = breakdownQuery.Where(e => e.ProductId == bp);

        var breakdowns = await breakdownQuery
            .GroupBy(e => new { e.ProductId, e.WarehouseId, e.ReferenceType })
            .Select(g => new
            {
                g.Key.ProductId,
                g.Key.WarehouseId,
                g.Key.ReferenceType,
                QuantityIn = g.Sum(e => e.QuantityIn),
                QuantityOut = g.Sum(e => e.QuantityOut),
            })
            .ToListAsync(ct);

        var breakdownByKey = breakdowns
            .Where(b => b.QuantityIn != 0 || b.QuantityOut != 0)
            .GroupBy(b => (b.ProductId, b.WarehouseId))
            .ToDictionary(
                g => g.Key,
                g => (IReadOnlyList<StockSummaryBreakdownDto>)g
                    .OrderBy(b => b.ReferenceType.ToString())
                    .Select(b => new StockSummaryBreakdownDto(b.ReferenceType.ToString(), b.QuantityIn, b.QuantityOut))
                    .ToList());

        var productIds = rows.Select(r => r.ProductId).Distinct().ToList();
        var warehouseIds = rows.Select(r => r.WarehouseId).Distinct().ToList();
        var products = await _db.Products.Where(p => productIds.Contains(p.Id)).ToDictionaryAsync(p => p.Id, ct);
        var warehouses = await _db.Warehouses.Where(w => warehouseIds.Contains(w.Id)).ToDictionaryAsync(w => w.Id, ct);

        // Rate and amount come from the SAME helper Stock Valuation uses
        // (IStockValueService.ValuationForAsync) — the two screens used to
        // price the same stock differently (here: qty × PurchasePrice there:
        // FIFO layers), which is what made the stock reports look wrong.
        var result = new List<StockSummaryRowDto>();
        foreach (var r in rows)
        {
            var product = products[r.ProductId];
            var (value, unitCost) = await _stockValue.ValuationForAsync(r.ProductId, r.WarehouseId, r.Balance, ct);
            result.Add(new StockSummaryRowDto(
                r.ProductId, product.Name,
                r.WarehouseId, warehouses[r.WarehouseId].Name,
                r.Opening, r.StockIn, r.StockOut,
                r.Balance, unitCost, value,
                breakdownByKey.TryGetValue((r.ProductId, r.WarehouseId), out var br)
                    ? br : Array.Empty<StockSummaryBreakdownDto>()));
        }

        return result
            .OrderBy(r => r.ProductName).ThenBy(r => r.WarehouseName)
            .ToList();
    }

    public async Task<IReadOnlyList<ReorderSuggestionDto>> GetReorderSuggestionsAsync(CancellationToken ct = default)
    {
        // Reorder level is a company-wide setting on the product, so it's checked against
        // stock summed across all of the company's warehouses, not warehouse-by-warehouse.
        // With a branch selected, "all warehouses" narrows to that branch's — running low
        // at one counter must not raise an alert here because another counter is full.
        var stockQuery = _db.StockLedgerEntries.Where(e => e.CompanyId == _currentUser.CompanyId);
        if (_currentUser.BranchId is { } activeBranch)
        {
            var branchWarehouseIds = await _db.Warehouses
                .Where(w => w.BranchId == activeBranch)
                .Select(w => w.Id)
                .ToListAsync(ct);
            stockQuery = stockQuery.Where(e => branchWarehouseIds.Contains(e.WarehouseId));
        }

        var balances = await stockQuery
            .GroupBy(e => e.ProductId)
            .Select(g => new { ProductId = g.Key, Balance = g.Sum(e => e.QuantityIn) - g.Sum(e => e.QuantityOut) })
            .ToDictionaryAsync(g => g.ProductId, g => g.Balance, ct);

        var products = await _db.Products
            .Where(p => p.CompanyId == _currentUser.CompanyId && !p.IsDeleted && p.IsActive && p.ReorderLevel > 0)
            .ToListAsync(ct);

        return products
            .Select(p => new ReorderSuggestionDto(
                p.Id, p.Name, p.ReorderLevel, balances.GetValueOrDefault(p.Id), p.ReorderLevel - balances.GetValueOrDefault(p.Id)))
            .Where(s => s.CurrentBalance <= s.ReorderLevel)
            .OrderByDescending(s => s.ShortBy)
            .ToList();
    }
}
