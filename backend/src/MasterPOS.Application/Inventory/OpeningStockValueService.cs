using MasterPOS.Application.Accounting;
using MasterPOS.Application.Common;
using MasterPOS.Domain.Accounting;
using MasterPOS.Domain.Common;
using MasterPOS.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace MasterPOS.Application.Inventory;

/// <summary>ONE-TIME perpetual-inventory cutover entry (decision 11/26/2026):
/// Dr Stock in Hand / Cr Capital Account for the stock the business already
/// holds when the perpetual model starts, so the balance sheet does not show
/// Rs.0 on a shelf full of goods.
///
/// Design notes worth keeping in mind:
/// <list type="bullet">
/// <item><b>Snapshot</b> — the amount is written into the journal's own lines
/// at posting time. Later purchases, sales or price edits move the ledgers
/// forward; they can never rewrite this entry, so the posted opening balance
/// stays a fixed historical fact.</item>
/// <item><b>Once, ever</b> — two independent guards make a second posting
/// impossible: the marker stamped on the entry (SourceDocumentNumber) and the
/// rule that Stock in Hand must still carry no journal line at all.
/// Opening-stock vouchers in Inventory are quantity-only — they have never
/// posted a journal — so they cannot double this up either.</item>
/// <item><b>Atomic</b> — guards, journal and audit row are written inside one
/// transaction; a failure anywhere leaves no half-posted state.</item>
/// </list>
/// It is deliberately NOT a recurring fiscal-year operation.</summary>
public class OpeningStockValueService : IOpeningStockValueService
{
    /// <summary>Stamps the journal so "already posted" stays checkable for the
    /// life of the company, no matter what happens to balances later.</summary>
    public const string Marker = "OPENING-STOCK-VALUE";

    private readonly MasterPosDbContext _db;
    private readonly ICurrentUserContext _currentUser;
    private readonly IAuditLogger _auditLogger;
    private readonly IStockValueService _stockValue;

    public OpeningStockValueService(MasterPosDbContext db, ICurrentUserContext currentUser, IAuditLogger auditLogger, IStockValueService stockValue)
    {
        _db = db;
        _currentUser = currentUser;
        _auditLogger = auditLogger;
        _stockValue = stockValue;
    }

    public Task<OpeningStockValueDto> PreviewAsync(DateOnly asOfDate, CancellationToken ct = default)
        => BuildAsync(_currentUser.CompanyId, asOfDate, null, ct);

    public async Task<OpeningStockValueDto> PostAsync(DateOnly asOfDate, CancellationToken ct = default)
    {
        var companyId = _currentUser.CompanyId;

        // Guard 1, up front so a repeat click never opens a transaction.
        if (await IsPostedAsync(companyId, ct))
            throw new AppException(
                "The opening stock value has already been posted. This is a one-time cutover entry — it can never be posted twice.");

        // Resolving (and, if needed, creating) the two accounts happens before
        // the transaction: account creation is its own small, safe write.
        var stockAccount = await AutopostJournalWriter.GetAccountAsync(
            _db, companyId, "Stock in Hand", AccountType.Asset, ct);
        var capitalAccount = await AutopostJournalWriter.GetAccountAsync(
            _db, companyId, "Capital Account", AccountType.Equity, ct);

        var rows = await ComputeRowsAsync(companyId, asOfDate, ct);
        var preview = await BuildAsync(companyId, asOfDate, rows, ct);
        if (preview.Posted)
            throw new AppException(
                "The opening stock value has already been posted. This is a one-time cutover entry — it can never be posted twice.");
        if (preview.ProductCount == 0 || preview.TotalValue <= 0m)
            throw new AppException(
                $"There is no stock to open as at {asOfDate:yyyy-MM-dd} — nothing to post.");

        var branchId = _currentUser.BranchId
            ?? throw new AppException("Your account has no default branch assigned.");

        await using var tx = await _db.Database.BeginTransactionAsync(ct);

        // Both guards re-checked INSIDE the transaction — the whole point of
        // "one-time" is that two concurrent requests cannot both win.
        if (await IsPostedAsync(companyId, ct))
            throw new AppException("The opening stock value has already been posted.");
        if (await _db.JournalEntryLines.AnyAsync(l => l.AccountId == stockAccount.Id, ct))
            throw new AppException(
                "Stock in Hand already carries journal entries, so an opening balance would double-count. Post opening balances before the first purchase or sale.");

        var journalNumber = await AutopostJournalWriter.GenerateJournalNumberAsync(_db, companyId, ct);
        var entry = AutopostJournalWriter.BuildEntry(
            companyId, branchId, journalNumber,
            $"Opening stock value as at {asOfDate:yyyy-MM-dd} (perpetual inventory cutover)",
            new (Guid AccountId, decimal Debit, decimal Credit, string? Narration)[]
            {
                (stockAccount.Id, preview.TotalValue, 0m, "Stock on hand at perpetual-inventory cutover"),
                (capitalAccount.Id, 0m, preview.TotalValue, "Capital introduced in the form of stock"),
            },
            VoucherTypes.Journal, Marker);
        // The user picks the date: a cutover booked on the 1st carries the 1st
        // even though the entry was written later.
        entry.EntryDate = asOfDate;

        _db.JournalEntries.Add(entry);
        await _db.SaveChangesAsync(ct);

        // Seed the FIFO layers from the SAME rows the journal was valued from,
        // inside the same transaction: Σ layers == Stock in Hand from the very
        // first moment, so every later consumption (a sale, a return, a count)
        // draws on value that is actually backed.
        foreach (var row in rows)
        {
            if (row.Quantity <= 0m || row.Value <= 0m) continue;
            await _stockValue.ReceiveAsync(row.WarehouseId, row.ProductId, row.Quantity,
                Math.Round(row.Value / row.Quantity, 6), "OpeningValue", entry.Id, ct);
        }

        await _auditLogger.LogAsync("Posted", "Accounting.JournalEntries", entry.Id,
            $"posted opening stock value Rs. {preview.TotalValue:0.00} as at {asOfDate:yyyy-MM-dd}", ct);
        await _db.SaveChangesAsync(ct);

        await tx.CommitAsync(ct);

        return preview with
        {
            Posted = true,
            PostedDate = asOfDate,
            PostedValue = preview.TotalValue,
            JournalNumber = journalNumber,
        };
    }

    private Task<bool> IsPostedAsync(Guid companyId, CancellationToken ct)
        => _db.JournalEntries.AnyAsync(
            e => e.CompanyId == companyId && e.SourceDocumentNumber == Marker, ct);

    /// <summary>What would be booked on <paramref name="asOfDate"/>: every
    /// counted product (Inventory or Raw — the same set the count sheet uses,
    /// so a Consumable that was expensed at purchase never reappears here)
    /// holding a positive balance in any warehouse, valued at its current
    /// PurchasePrice and aggregated per warehouse for the review screen.
    /// Already-posted state comes back with it so the screen can swap the
    /// button for the receipt.</summary>
    private async Task<OpeningStockValueDto> BuildAsync(Guid companyId, DateOnly asOfDate, List<ValueRow>? knownRows, CancellationToken ct)
    {
        // The posting path passes its rows in so the receipt, the journal and
        // the seeded layers all come from ONE snapshot of stock instead of
        // three reads that could straddle a concurrent sale.
        var rows = knownRows ?? await ComputeRowsAsync(companyId, asOfDate, ct);

        var warehouseIds = rows.Select(r => r.WarehouseId).Distinct().ToList();
        var warehouseNames = warehouseIds.Count == 0
            ? new Dictionary<Guid, string>()
            : await _db.Warehouses
                .Where(w => warehouseIds.Contains(w.Id))
                .ToDictionaryAsync(w => w.Id, w => w.Name, ct);

        var warehouses = rows
            .GroupBy(r => r.WarehouseId)
            .Select(g => new OpeningStockValueWarehouseDto(
                g.Key,
                warehouseNames.GetValueOrDefault(g.Key, "Unknown warehouse"),
                Math.Round(g.Sum(r => r.Quantity), 2),
                Math.Round(g.Sum(r => r.Value), 2)))
            .OrderByDescending(w => w.Value)
            .ToList();

        var posted = await _db.JournalEntries
            .Include(e => e.Lines)
            .FirstOrDefaultAsync(e => e.CompanyId == companyId && e.SourceDocumentNumber == Marker, ct);

        return new OpeningStockValueDto(
            asOfDate,
            posted is not null,
            rows.Select(r => r.ProductId).Distinct().Count(),
            Math.Round(rows.Sum(r => r.Quantity), 2),
            Math.Round(rows.Sum(r => r.Value), 2),
            warehouses,
            posted?.EntryDate,
            posted is null ? null : posted.Lines.Where(l => l.DebitAmount > 0m).Sum(l => l.DebitAmount),
            posted?.JournalNumber);
    }

    /// <summary>The per-product, per-warehouse detail behind both the preview
    /// and the cutover posting — the SAME rows for the numbers on screen and
    /// for the FIFO layers seeded from them, so the preview can never promise
    /// a figure the posting does not keep.</summary>
    private async Task<List<ValueRow>> ComputeRowsAsync(Guid companyId, DateOnly asOfDate, CancellationToken ct)
    {
        var balances = await _db.StockLedgerEntries
            .Where(e => e.CompanyId == companyId && e.MovementDate <= asOfDate)
            .GroupBy(e => new { e.ProductId, e.WarehouseId })
            .Select(g => new { g.Key.ProductId, g.Key.WarehouseId, Balance = g.Sum(x => x.QuantityIn - x.QuantityOut) })
            .ToListAsync(ct);

        var productIds = balances.Select(b => b.ProductId).Distinct().ToList();
        var products = productIds.Count == 0
            ? new Dictionary<Guid, decimal>()
            : await _db.Products
                .Where(p => productIds.Contains(p.Id) && !p.IsDeleted
                            && (p.ProductType == ProductType.Inventory || p.ProductType == ProductType.Raw))
                .ToDictionaryAsync(p => p.Id, p => p.PurchasePrice, ct);

        return balances
            .Where(b => b.Balance > 0 && products.ContainsKey(b.ProductId))
            .Select(b => new ValueRow(
                b.ProductId,
                b.WarehouseId,
                b.Balance,
                Math.Round(b.Balance * products[b.ProductId], 2)))
            .ToList();
    }

    private sealed record ValueRow(Guid ProductId, Guid WarehouseId, decimal Quantity, decimal Value);
}
