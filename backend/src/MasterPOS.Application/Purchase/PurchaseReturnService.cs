using MasterPOS.Application.Accounting;
using MasterPOS.Application.Common;
using MasterPOS.Application.Inventory;
using MasterPOS.Application.Masters;
using MasterPOS.Domain.Accounting;
using MasterPOS.Domain.Common;
using MasterPOS.Domain.Core;
using MasterPOS.Domain.Inventory;
using MasterPOS.Domain.Masters;
using MasterPOS.Domain.Purchase;
using MasterPOS.Domain.Sales;
using MasterPOS.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using System.Text.RegularExpressions;

namespace MasterPOS.Application.Purchase;

public class PurchaseReturnService : IPurchaseReturnService
{
    private readonly MasterPosDbContext _db;
    private readonly ICurrentUserContext _currentUser;
    private readonly IAuditLogger _auditLogger;

    private readonly IStockValueService _stockValue;

    public PurchaseReturnService(MasterPosDbContext db, ICurrentUserContext currentUser, IAuditLogger auditLogger, IStockValueService stockValue)
    {
        _db = db;
        _currentUser = currentUser;
        _auditLogger = auditLogger;
        _stockValue = stockValue;
    }

    public async Task<PurchaseReturnDto> CreateAsync(CreatePurchaseReturnRequest request, CancellationToken ct = default)
    {
        var branchId = _currentUser.BranchId
            ?? throw new AppException("Your account has no default branch assigned.");

        var supplier = await _db.Parties.SingleOrDefaultAsync(
            p => p.Id == request.SupplierId && p.CompanyId == _currentUser.CompanyId && !p.IsDeleted, ct)
            ?? throw new AppException("The selected supplier does not exist.");
        if (supplier.PartyType == PartyType.Customer)
            throw new AppException($"'{supplier.Name}' is set up as a Customer, not a Supplier.");

        if (request.OriginalPurchaseInvoiceId is { } originalId)
            await ValidateRefInvoiceAsync(originalId, request.SupplierId, ct);

        ValidateBillDiscount(NormalizeDiscountType(request.DiscountType), request.DiscountValue ?? 0m);

        var fiscalYear = await FiscalYearResolver.ResolveAsync(
            _db, _currentUser.CompanyId, request.ReturnDate, ct);

        var referencedMode = await ResolveReferencedModeAsync(request.OriginalPurchaseInvoiceId, ct);

        var ret = new PurchaseReturn
        {
            CompanyId = _currentUser.CompanyId,
            BranchId = branchId,
            ReturnNumber = await GenerateNumberAsync(fiscalYear, ct),
            SupplierId = supplier.Id,
            OriginalPurchaseInvoiceId = request.OriginalPurchaseInvoiceId,
            ReturnDate = request.ReturnDate,
            ReturnDateBs = ValidateBsDate(request.ReturnDateBs),
            BillType = NormalizeBillType(request.BillType),
            Mode = string.IsNullOrWhiteSpace(request.Mode) ? referencedMode ?? PurchaseInvoiceMode.Mixed : ResolvePurchaseMode(request.Mode),
            DiscountType = NormalizeDiscountType(request.DiscountType),
            DiscountValue = request.DiscountValue ?? 0m,
            Narration = request.Narration,
            Status = DocumentStatus.Draft,
            FiscalYearId = fiscalYear.Id,
        };
        _db.PurchaseReturns.Add(ret);
        await _db.SaveChangesAsync(ct);

        return ToDto(await GetOwnedAsync(ret.Id, ct));
    }

    public async Task<PurchaseReturnDto> UpdateHeaderAsync(Guid returnId, UpdatePurchaseReturnHeaderRequest request, CancellationToken ct = default)
    {
        var ret = await GetOwnedAsync(returnId, ct);
        EnsureEditable(ret);

        var supplier = await _db.Parties.SingleOrDefaultAsync(
            p => p.Id == request.SupplierId && p.CompanyId == _currentUser.CompanyId && !p.IsDeleted, ct)
            ?? throw new AppException("The selected supplier does not exist.");
        if (supplier.PartyType == PartyType.Customer)
            throw new AppException($"'{supplier.Name}' is set up as a Customer, not a Supplier.");

        if (request.OriginalPurchaseInvoiceId is { } originalId)
            await ValidateRefInvoiceAsync(originalId, request.SupplierId, ct);

        ValidateBillDiscount(NormalizeDiscountType(request.DiscountType), request.DiscountValue ?? 0m);

        var mode = string.IsNullOrWhiteSpace(request.Mode) ? await ResolveReferencedModeAsync(request.OriginalPurchaseInvoiceId, ct) ?? PurchaseInvoiceMode.Mixed : ResolvePurchaseMode(request.Mode);
        ValidateModeAgainstLines(mode, ret.Lines);

        ret.SupplierId = supplier.Id;
        ret.OriginalPurchaseInvoiceId = request.OriginalPurchaseInvoiceId;
        ret.ReturnDate = request.ReturnDate;
        ret.ReturnDateBs = ValidateBsDate(request.ReturnDateBs);
        ret.BillType = NormalizeBillType(request.BillType);
        ret.Mode = mode;
        ret.DiscountType = NormalizeDiscountType(request.DiscountType);
        ret.DiscountValue = request.DiscountValue ?? 0m;
        ret.Narration = request.Narration;
        await _db.SaveChangesAsync(ct);
        await RecalculateTotalsAsync(returnId, ct);
        await _auditLogger.LogAsync("Updated", "Purchase.PurchaseReturns", ret.Id,
            $"updated header of draft return {ret.ReturnNumber}", ct);

        return ToDto(await GetOwnedAsync(returnId, ct));
    }

    public async Task<PurchaseReturnDto> GetAsync(Guid id, CancellationToken ct = default)
        => ToDto(await GetOwnedAsync(id, ct));

    public async Task<IReadOnlyList<PurchaseReturnDto>> ListAsync(string? status = null, CancellationToken ct = default)
    {
        var query = _db.PurchaseReturns
            .Include(r => r.Supplier)
            .Include(r => r.OriginalPurchaseInvoice)
            .Include(r => r.Lines).ThenInclude(l => l.Product)
            .Include(r => r.Lines).ThenInclude(l => l.Account)
            .Include(r => r.Lines).ThenInclude(l => l.Unit)
            .Where(r => r.CompanyId == _currentUser.CompanyId && !r.IsDeleted)
            .ForActiveBranch(_currentUser.BranchId, r => r.BranchId);

        if (!string.IsNullOrWhiteSpace(status))
        {
            if (!Enum.TryParse<DocumentStatus>(status, ignoreCase: true, out var parsed))
                throw new AppException($"Unknown status '{status}'.");
            query = query.Where(r => r.Status == parsed);
        }

        var returns = await query.OrderByDescending(r => r.ReturnDate).ToListAsync(ct);
        return returns.Select(ToDto).ToList();
    }

    public async Task<ReturnableItemsDto> GetReturnableAsync(Guid invoiceId, CancellationToken ct = default)
    {
        var invoice = await _db.PurchaseInvoices
            .Include(i => i.Lines).ThenInclude(l => l.Product).ThenInclude(p => p!.Unit)
            .Include(i => i.Lines).ThenInclude(l => l.Product).ThenInclude(p => p!.UnitConversions)
            .Include(i => i.Lines).ThenInclude(l => l.Account)
            .SingleOrDefaultAsync(
                i => i.Id == invoiceId && i.CompanyId == _currentUser.CompanyId && !i.IsDeleted, ct)
            ?? throw new AppException("The referenced purchase invoice does not exist.");

        var alreadyReturned = await _db.PurchaseReturns
            .Include(r => r.Lines).ThenInclude(l => l.Product).ThenInclude(p => p!.UnitConversions)
            .Where(r => r.CompanyId == _currentUser.CompanyId
                && r.OriginalPurchaseInvoiceId == invoiceId
                && r.Status == DocumentStatus.Posted
                && !r.IsDeleted)
            .SelectMany(r => r.Lines)
            .ToListAsync(ct);

        var productItems = invoice.Lines
            .Where(l => l.ProductId is not null)
            .GroupBy(l => l.ProductId!.Value)
            .Select(g =>
            {
                var product = g.First().Product!;
                var purchasedBase = g.Sum(l => ConvertToBaseUnit(l.Product!, l.UnitId, l.Quantity));
                var returnedBase = alreadyReturned
                    .Where(l => l.ProductId == product.Id)
                    .Sum(l => ConvertToBaseUnit(l.Product!, l.UnitId, l.Quantity));
                var totalBaseQty = g.Sum(l => ConvertToBaseUnit(l.Product!, l.UnitId, l.Quantity));
                var rate = totalBaseQty > 0
                    ? g.Sum(l => ConvertRateToBaseUnit(l.Product!, l.UnitId, l.Rate) * ConvertToBaseUnit(l.Product!, l.UnitId, l.Quantity)) / totalBaseQty
                    : 0m;
                var vat = totalBaseQty > 0
                    ? g.Sum(l => l.VatPercent * ConvertToBaseUnit(l.Product!, l.UnitId, l.Quantity)) / totalBaseQty
                    : 0m;
                return new ReturnableItemDto(
                    product.Id, product.Name, null, null, null,
                    product.UnitId, product.Unit.Name,
                    Math.Round(purchasedBase, 3), Math.Round(returnedBase, 3), Math.Round(Math.Max(purchasedBase - returnedBase, 0m), 3),
                    Math.Round(rate, 2), Math.Round(vat, 2));
            });

        // NonTrading (expense-ledger) lines are returned by quantity too — the
        // same unit/rate they were bought in, capped against what the invoice
        // still has left (quantities, no base-unit conversion).
        var expenseItems = invoice.Lines
            .Where(l => l.AccountId is not null)
            .GroupBy(l => l.AccountId!.Value)
            .Select(g =>
            {
                var first = g.First();
                var purchasedQty = g.Sum(l => l.Quantity);
                var returnedQty = alreadyReturned
                    .Where(l => l.AccountId == first.AccountId)
                    .Sum(l => l.Quantity);
                var totalQty = g.Sum(l => l.Quantity);
                var rate = totalQty > 0
                    ? g.Sum(l => l.Rate * l.Quantity) / totalQty
                    : 0m;
                var vat = totalQty > 0
                    ? g.Sum(l => l.VatPercent * l.Quantity) / totalQty
                    : 0m;
                return new ReturnableItemDto(
                    null, null, first.AccountId, first.Account?.Name, first.Description,
                    first.UnitId, first.Unit?.Name ?? "unit",
                    Math.Round(purchasedQty, 3), Math.Round(returnedQty, 3), Math.Round(Math.Max(purchasedQty - returnedQty, 0m), 3),
                    Math.Round(rate, 2), Math.Round(vat, 2));
            });

        return new ReturnableItemsDto(invoiceId, productItems
            .Concat(expenseItems)
            .OrderBy(x => x.ProductName ?? x.AccountName ?? x.Description ?? "")
            .ToList());
    }

    public async Task<PurchaseReturnDto> AddLineAsync(Guid returnId, AddPurchaseReturnLineRequest request, CancellationToken ct = default)
    {
        var ret = await GetOwnedAsync(returnId, ct);
        EnsureEditable(ret);

        Product? product = null;
        if (request.AccountId is Guid accountId)
        {
            EnsureLineKindAllowed(ret.Mode, isExpense: true);
            await ValidateExpenseAccountAsync(accountId, ct);
            if (string.IsNullOrWhiteSpace(request.Description))
                throw new AppException("Add a description for this expense line (e.g. \"Thermal rolls - returned\").");
        }
        else
        {
            EnsureLineKindAllowed(ret.Mode, isExpense: false);
            product = await ValidateReturnableProductAsync(request.ProductId!.Value, ct);
            await ValidateUnitForProductAsync(product, request.UnitId, ct);
        }

        var (discountType, discountValue) = ResolveLineDiscount(request.DiscountType, request.DiscountValue, request.DiscountPercent);
        ValidateLineNumbers(request.Quantity, request.Rate, discountType, discountValue, request.VatPercent);

        if (product is not null)
            await EnforceReturnableCapAsync(ret, product, request.UnitId, request.Quantity, ct);
        else
            await EnforceExpenseCapAsync(ret, request.AccountId!.Value, request.Quantity, ct);

        _db.PurchaseReturnLines.Add(new PurchaseReturnLine
        {
            PurchaseReturnId = ret.Id,
            ProductId = request.ProductId,
            AccountId = request.AccountId,
            Description = string.IsNullOrWhiteSpace(request.Description) ? null : request.Description.Trim(),
            UnitId = request.UnitId,
            Quantity = request.Quantity,
            Rate = request.Rate,
            DiscountType = discountType,
            DiscountValue = discountValue,
            VatPercent = request.VatPercent,
            LineAmount = ComputeLineAmount(request.Quantity, request.Rate, discountType, discountValue, request.VatPercent),
        });
        await _db.SaveChangesAsync(ct);

        await RecalculateTotalsAsync(returnId, ct);
        return ToDto(await GetOwnedAsync(returnId, ct));
    }

    public async Task<PurchaseReturnDto> UpdateLineAsync(Guid returnId, Guid lineId, UpdatePurchaseReturnLineRequest request, CancellationToken ct = default)
    {
        var ret = await GetOwnedAsync(returnId, ct);
        EnsureEditable(ret);

        var line = ret.Lines.SingleOrDefault(l => l.Id == lineId)
            ?? throw new AppException("Return line not found.");
        if (line.Product is not null)
            await ValidateUnitForProductAsync(line.Product, request.UnitId, ct);
        var (discountType, discountValue) = ResolveLineDiscount(request.DiscountType, request.DiscountValue, request.DiscountPercent);
        ValidateLineNumbers(request.Quantity, request.Rate, discountType, discountValue, request.VatPercent);
        if (line.Product is not null)
            await EnforceReturnableCapAsync(ret, line.Product, request.UnitId, request.Quantity, ct, excludeLineId: lineId);
        else
            await EnforceExpenseCapAsync(ret, line.AccountId!.Value, request.Quantity, ct, excludeLineId: lineId);

        line.UnitId = request.UnitId;
        line.Quantity = request.Quantity;
        line.Rate = request.Rate;
        line.DiscountType = discountType;
        line.DiscountValue = discountValue;
        line.VatPercent = request.VatPercent;
        line.Description = string.IsNullOrWhiteSpace(request.Description) ? null : request.Description.Trim();
        line.LineAmount = ComputeLineAmount(request.Quantity, request.Rate, discountType, discountValue, request.VatPercent);
        await _db.SaveChangesAsync(ct);

        await RecalculateTotalsAsync(returnId, ct);
        return ToDto(await GetOwnedAsync(returnId, ct));
    }

    public async Task<PurchaseReturnDto> RemoveLineAsync(Guid returnId, Guid lineId, CancellationToken ct = default)
    {
        var ret = await GetOwnedAsync(returnId, ct);
        EnsureEditable(ret);

        var line = ret.Lines.SingleOrDefault(l => l.Id == lineId)
            ?? throw new AppException("Return line not found.");
        _db.PurchaseReturnLines.Remove(line);
        await _db.SaveChangesAsync(ct);

        await RecalculateTotalsAsync(returnId, ct);
        return ToDto(await GetOwnedAsync(returnId, ct));
    }

    public async Task<PurchaseReturnDto> PostAsync(Guid returnId, CancellationToken ct = default)
    {
        var ret = await GetOwnedAsync(returnId, ct);
        if (ret.Status == DocumentStatus.Cancelled)
            throw new AppException($"Return {ret.ReturnNumber} is Cancelled and cannot be posted.");
        if (ret.Lines.Count == 0)
            throw new AppException("Add at least one item before posting.");

        // Re-posting an already-Posted return (edits are allowed on posted
        // documents, mirroring invoices) reverses the prior stock movement and
        // the auto journal first so neither is applied twice.
        if (ret.Status == DocumentStatus.Posted)
        {
            var oldStock = await _db.StockLedgerEntries
                .Where(e => e.ReferenceType == StockReferenceType.PurchaseReturn && e.ReferenceId == ret.Id)
                .ToListAsync(ct);
            _db.StockLedgerEntries.RemoveRange(oldStock);

            if (ret.JournalEntryId is Guid journalId)
            {
                var oldJournal = await _db.JournalEntries
                    .Include(e => e.Lines)
                    .SingleOrDefaultAsync(e => e.Id == journalId && e.CompanyId == _currentUser.CompanyId, ct);
                if (oldJournal is not null)
                    _db.JournalEntries.Remove(oldJournal);
            }
            await _db.SaveChangesAsync(ct);
        }

        var today = DateOnly.FromDateTime(DateTime.UtcNow);
        foreach (var line in ret.Lines)
        {
            // A NonTrading (expense-account) line reverses to its own expense
            // ledger via the journal; it has no product, warehouse or stock side.
            if (line.Product is not { } product)
                continue;

            await EnforceReturnableCapAsync(ret, product, line.UnitId, line.Quantity, ct, excludeLineId: line.Id);

            // A Consumable is returned the same way it was bought — as a pure
            // purchasing movement with no inventory side, so it must not create
            // a StockLedgerEntry (mirror of PurchaseInvoiceService.PostAsync).
            if (product.ProductType == ProductType.Consumable)
                continue;

            var warehouseId = product.DefaultWarehouseId
                ?? throw new AppException($"'{product.Name}' has no default warehouse — set one before posting this return.");

            // Returned in a bulk unit → deducted from stock in the product's
            // own base unit using this product's own conversion table — the
            // mirror image of the posting in PurchaseInvoiceService.
            var returnQty = ConvertToBaseUnit(product, line.UnitId, line.Quantity);
            _db.StockLedgerEntries.Add(new StockLedgerEntry
            {
                CompanyId = _currentUser.CompanyId,
                WarehouseId = warehouseId,
                ProductId = product.Id,
                MovementDate = today,
                QuantityOut = returnQty,
                ReferenceType = StockReferenceType.PurchaseReturn,
                ReferenceId = ret.Id,
                CreatedByUserId = _currentUser.UserId,
            });
        }

        ret.Status = DocumentStatus.Posted;
        await _db.SaveChangesAsync(ct);
        await _auditLogger.LogAsync("Posted", "Purchase.PurchaseReturns", ret.Id,
            $"posted return {ret.ReturnNumber} (Rs. {ret.GrandTotalAmount:0.00})", ct);
        ret.JournalEntryId = await PostReturnJournalAsync(ret, ct);
        await _db.SaveChangesAsync(ct);
        return ToDto(await GetOwnedAsync(returnId, ct));
    }

    /// <summary>A posted return reverses the purchase: debit Sundry Creditors
    /// for the credit the supplier owns us, credit each stocked trading line's
    /// Stock in Hand net back (perpetual inventory — the goods left the shelf
    /// again), credit Consumable lines to Cost of Goods Sold and each
    /// NonTrading line's own expense ledger, plus Input VAT back for the
    /// recoverable tax, so the supplier's liability and the captured value on
    /// the books fall the moment the goods go back. Round-off is reversed to
    /// the opposite side.</summary>
    private async Task<Guid> PostReturnJournalAsync(PurchaseReturn ret, CancellationToken ct)
    {
        var stockAccount = await AutopostJournalWriter.GetAccountAsync(_db, _currentUser.CompanyId, "Stock in Hand", AccountType.Asset, ct);
        var purchaseAccount = await AutopostJournalWriter.GetAccountAsync(_db, _currentUser.CompanyId, "Cost of Goods Sold", AccountType.Expense, ct);
        var inputVatAccount = await AutopostJournalWriter.GetAccountAsync(_db, _currentUser.CompanyId, "Input VAT", AccountType.Asset, ct);
        var roundingAccount = await AutopostJournalWriter.GetAccountAsync(_db, _currentUser.CompanyId, "Rounding", AccountType.Income, ct);
        var payableAccount = await AutopostJournalWriter.GetAccountAsync(_db, _currentUser.CompanyId, "Sundry Creditors", AccountType.Liability, ct);

        var netPurchases = ret.SubTotalAmount - ret.DiscountAmount;
        var lines = new List<(Guid AccountId, decimal Debit, decimal Credit, string? Narration)>();
        if (ret.GrandTotalAmount != 0m)
            lines.Add((payableAccount.Id, ret.GrandTotalAmount, 0m, "Credit owed by supplier for returned goods"));

        // Split the reversed net back to the same accounts the purchase posted:
        // stocked trading lines back off Stock in Hand, Consumable trading lines
        // back off Cost of Goods Sold, NonTrading lines their own expense
        // ledger — credit side of the return journal. Same proration + rounding
        // tail as PurchaseInvoiceService.PostPurchaseJournalAsync, mirrored.
        static bool IsStocked(Product? product) => product is not null && product.ProductType != ProductType.Consumable;
        var lineNets = ret.Lines
            .Select(l => (Account: l.ProductId is null
                    ? (l.AccountId ?? purchaseAccount.Id)
                    : (IsStocked(l.Product) ? stockAccount.Id : purchaseAccount.Id),
                Net: l.Quantity * l.Rate - LineDiscountAmount(l.Quantity, l.Rate, l.DiscountType, l.DiscountValue)))
            .ToList();
        var baseAfterLineDiscount = lineNets.Sum(x => x.Net);
        var billDiscount = ret.DiscountAmount - ret.Lines.Sum(l => LineDiscountAmount(l.Quantity, l.Rate, l.DiscountType, l.DiscountValue));
        var scale = baseAfterLineDiscount > 0m ? 1m - billDiscount / baseAfterLineDiscount : 0m;

        var buckets = new Dictionary<Guid, decimal>();
        foreach (var (account, net) in lineNets)
            buckets[account] = buckets.GetValueOrDefault(account) + net * scale;

        var netLines = buckets.Select(b => (Account: b.Key, Amount: Math.Round(b.Value, 2))).ToList();
        var creditSum = netLines.Sum(l => l.Amount);
        var tail = netPurchases - creditSum;
        if (tail != 0m)
        {
            var fallbackIdx = netLines.FindIndex(l => l.Account == stockAccount.Id);
            if (fallbackIdx < 0) fallbackIdx = netLines.FindIndex(l => l.Account == purchaseAccount.Id);
            if (fallbackIdx < 0) fallbackIdx = netLines.Count - 1;
            netLines[fallbackIdx] = (netLines[fallbackIdx].Account, netLines[fallbackIdx].Amount + tail);
        }

        // FIFO (decision 11/26/2026): what leaves the shelf is worth what the
        // OLDEST layers said it cost, not what this return invoice says — and
        // Stock in Hand has to fall by exactly that much or Σ layers stops
        // matching the ledger. The difference (the price moved between
        // receipt and return) is posted to Cost of Goods Sold explicitly
        // rather than quietly absorbed.
        var fifoStock = 0m;
        foreach (var line in ret.Lines)
        {
            if (line.Product is not { } stocked || !IsStocked(stocked) || stocked.DefaultWarehouseId is not Guid warehouseId)
                continue;
            var returnedQty = ConvertToBaseUnit(stocked, line.UnitId, line.Quantity);
            if (returnedQty <= 0m) continue;
            fifoStock += await _stockValue.ConsumeAsync(warehouseId, stocked.Id, returnedQty, "PurchaseReturn", ret.Id, ct);
        }
        fifoStock = Math.Round(fifoStock, 2);

        var invoicedStock = netLines.Where(l => l.Account == stockAccount.Id).Sum(l => l.Amount);
        var costVariance = Math.Round(invoicedStock - fifoStock, 2);
        if (costVariance != 0m)
        {
            for (var i = 0; i < netLines.Count; i++)
            {
                if (netLines[i].Account != stockAccount.Id) continue;
                netLines[i] = (stockAccount.Id, fifoStock);
            }
        }

        foreach (var (account, amount) in netLines)
        {
            if (amount == 0m) continue;
            var narration = account == purchaseAccount.Id || account == stockAccount.Id
                ? "Purchase reversal (returned goods)"
                : "Non-trading purchase reversal (returned goods)";
            lines.Add((account, 0m, amount, narration));
        }

        if (costVariance > 0m)
            lines.Add((purchaseAccount.Id, 0m, costVariance, "Cost difference on returned goods (FIFO)"));
        else if (costVariance < 0m)
            lines.Add((purchaseAccount.Id, -costVariance, 0m, "Cost difference on returned goods (FIFO)"));

        // A line must carry exactly one non-zero side (CK_JournalEntryLines_OneSided).
        if (ret.VatAmount != 0m)
            lines.Add((inputVatAccount.Id, 0m, ret.VatAmount, "Input VAT reversal (recoverable)"));
        if (ret.RoundOffAmount != 0m)
            lines.Add(ret.RoundOffAmount > 0
                ? (roundingAccount.Id, 0m, ret.RoundOffAmount, "Round-off uplift reversed")
                : (roundingAccount.Id, -ret.RoundOffAmount, 0m, "Round-off reduction reversed"));

        var journalNumber = await AutopostJournalWriter.GenerateJournalNumberAsync(_db, _currentUser.CompanyId, ct);
        var entry = AutopostJournalWriter.BuildEntry(
            _currentUser.CompanyId, ret.BranchId, journalNumber,
            $"Return {ret.ReturnNumber} — {ret.Lines.Sum(l => l.Quantity)} item(s)", lines,
            VoucherTypes.DebitNote, ret.ReturnNumber);
        _db.JournalEntries.Add(entry);
        await _db.SaveChangesAsync(ct);
        await _auditLogger.LogAsync("Posted", "Accounting.JournalEntries", entry.Id,
            $"auto-posted return journal {journalNumber} (Rs. {ret.GrandTotalAmount:0.00})", ct);
        return entry.Id;
    }

    public async Task<PurchaseReturnDto> CancelAsync(Guid returnId, CancellationToken ct = default)
    {
        var ret = await GetOwnedAsync(returnId, ct);
        if (ret.Status != DocumentStatus.Draft)
            throw new AppException($"Return {ret.ReturnNumber} is {ret.Status} and can no longer be cancelled.");

        ret.Status = DocumentStatus.Cancelled;
        await _db.SaveChangesAsync(ct);
        await _auditLogger.LogAsync("Cancelled", "Purchase.PurchaseReturns", ret.Id, $"cancelled return {ret.ReturnNumber}", ct);
        return ToDto(ret);
    }

    /// <summary>How much more of one product this return may still take back, in
    /// the product's base unit, counting everything already bought on the
    /// referenced invoice minus everything already returned on Posted returns
    /// (and this document's own existing lines). Returns null for a standalone
    /// return with no referenced invoice — an open return has no cap.</summary>
    private async Task<decimal?> RemainingBaseAsync(PurchaseReturn ret, Guid productId, Guid? excludeLineId, CancellationToken ct)
    {
        if (ret.OriginalPurchaseInvoiceId is not Guid oid)
            return null;

        var purchasedLines = await _db.PurchaseInvoiceLines
            .Include(l => l.Product).ThenInclude(p => p!.UnitConversions)
            .Where(l => l.PurchaseInvoiceId == oid && l.ProductId == productId)
            .ToListAsync(ct);
        if (purchasedLines.Count == 0)
            return 0m;

        var purchasedBase = purchasedLines.Sum(l => ConvertToBaseUnit(l.Product!, l.UnitId, l.Quantity));

        var returnedFromOthers = await _db.PurchaseReturns
            .Include(r => r.Lines).ThenInclude(l => l.Product).ThenInclude(p => p!.UnitConversions)
            .Where(r => r.CompanyId == _currentUser.CompanyId
                && r.OriginalPurchaseInvoiceId == oid
                && r.Status == DocumentStatus.Posted
                && r.Id != ret.Id
                && !r.IsDeleted)
            .SelectMany(r => r.Lines)
            .Where(l => l.ProductId == productId)
            .ToListAsync(ct);
        var returnedBase = returnedFromOthers.Sum(l => ConvertToBaseUnit(l.Product!, l.UnitId, l.Quantity));

        var ownBase = ret.Lines
            .Where(l => l.ProductId == productId && l.Id != excludeLineId)
            .Sum(l => ConvertToBaseUnit(l.Product!, l.UnitId, l.Quantity));

        return Math.Max(purchasedBase - returnedBase - ownBase, 0m);
    }

    private async Task EnforceReturnableCapAsync(PurchaseReturn ret, Product product, Guid unitId, decimal quantity, CancellationToken ct, Guid? excludeLineId = null)
    {
        var remaining = await RemainingBaseAsync(ret, product.Id, excludeLineId, ct);
        if (remaining is null)
            return;

        var qtyBase = ConvertToBaseUnit(product, unitId, quantity);
        if (qtyBase > remaining)
        {
            var unitName = (await _db.Units.SingleOrDefaultAsync(u => u.Id == product.UnitId, ct))?.Name ?? "unit";
            throw new AppException(
                $"Only {remaining:0.###} {unitName} of '{product.Name}' is still returnable from the referenced invoice " +
                $"({qtyBase:0.###} {unitName} requested).");
        }
    }

    /// <summary>How much more of one expense ledger this return may still take
    /// back, in raw quantity — everything bought under that AccountId on the
    /// referenced invoice minus everything returned on Posted returns (and this
    /// document's own lines). Returns null for a standalone return.</summary>
    private async Task<decimal?> RemainingQtyForAccountAsync(PurchaseReturn ret, Guid accountId, Guid? excludeLineId, CancellationToken ct)
    {
        if (ret.OriginalPurchaseInvoiceId is not Guid oid)
            return null;

        var purchased = await _db.PurchaseInvoiceLines
            .Where(l => l.PurchaseInvoiceId == oid && l.AccountId == accountId)
            .SumAsync(l => (decimal?)l.Quantity, ct) ?? 0m;
        if (purchased <= 0m)
            return 0m;

        var returned = await _db.PurchaseReturns
            .Where(r => r.CompanyId == _currentUser.CompanyId
                && r.OriginalPurchaseInvoiceId == oid
                && r.Status == DocumentStatus.Posted
                && r.Id != ret.Id
                && !r.IsDeleted)
            .SelectMany(r => r.Lines)
            .Where(l => l.AccountId == accountId)
            .SumAsync(l => (decimal?)l.Quantity, ct) ?? 0m;

        var own = ret.Lines
            .Where(l => l.AccountId == accountId && l.Id != excludeLineId)
            .Sum(l => l.Quantity);

        return Math.Max(purchased - returned - own, 0m);
    }

    private async Task EnforceExpenseCapAsync(PurchaseReturn ret, Guid accountId, decimal quantity, CancellationToken ct, Guid? excludeLineId = null)
    {
        var remaining = await RemainingQtyForAccountAsync(ret, accountId, excludeLineId, ct);
        if (remaining is null)
            return;
        if (quantity > remaining)
            throw new AppException(
                $"Only {remaining:0.###} of this expense ledger is still returnable from the referenced invoice " +
                $"({quantity:0.###} requested).");
    }

    /// <summary>The invoice's mode when a return references one — returns mirror
    /// the document they reverse so the same line kinds stay allowed.</summary>
    private async Task<PurchaseInvoiceMode?> ResolveReferencedModeAsync(Guid? invoiceId, CancellationToken ct)
    {
        if (invoiceId is not Guid id)
            return null;
        return await _db.PurchaseInvoices
            .Where(i => i.Id == id)
            .Select(i => (PurchaseInvoiceMode?)i.Mode)
            .SingleOrDefaultAsync(ct);
    }

    private static PurchaseInvoiceMode ResolvePurchaseMode(string? mode)
    {
        if (string.IsNullOrWhiteSpace(mode) || string.Equals(mode, "Trading", StringComparison.OrdinalIgnoreCase))
            return PurchaseInvoiceMode.Trading;
        if (Enum.TryParse<PurchaseInvoiceMode>(mode, ignoreCase: true, out var parsed))
            return parsed;
        throw new AppException($"Unknown purchase mode '{mode}' — expected Trading, NonTrading or Mixed.");
    }

    private static void EnsureLineKindAllowed(PurchaseInvoiceMode mode, bool isExpense)
    {
        if (mode == PurchaseInvoiceMode.Trading && isExpense)
            throw new AppException("This is a Trading return — Expense-ledger lines aren't allowed. Switch the document to Non-Trading or Mixed at the top first.");
        if (mode == PurchaseInvoiceMode.NonTrading && !isExpense)
            throw new AppException("This is a Non-Trading return — product lines aren't allowed. Switch the document to Trading or Mixed at the top first.");
    }

    private static void ValidateModeAgainstLines(PurchaseInvoiceMode mode, IEnumerable<PurchaseReturnLine> lines)
    {
        foreach (var line in lines)
        {
            var isExpense = line.AccountId is not null;
            if (isExpense && mode == PurchaseInvoiceMode.Trading)
                throw new AppException("This return already has expense lines, so it can't be switched to Trading — use Mixed instead.");
            if (!isExpense && mode == PurchaseInvoiceMode.NonTrading)
                throw new AppException("This return already has product lines, so it can't be switched to Non-Trading — use Mixed instead.");
        }
    }

    private async Task<ChartOfAccount> ValidateExpenseAccountAsync(Guid accountId, CancellationToken ct)
    {
        var account = await _db.ChartOfAccounts
            .SingleOrDefaultAsync(a => a.Id == accountId && a.CompanyId == _currentUser.CompanyId && !a.IsDeleted, ct)
            ?? throw new AppException("The selected expense ledger does not exist.");
        if (account.IsGroup)
            throw new AppException($"'{account.Name}' is a group account — pick a leaf expense ledger.");
        if (account.AccountType != AccountType.Expense)
            throw new AppException($"'{account.Name}' is not an Expense account — non-trading lines must post to an expense ledger.");
        return account;
    }

    private async Task<PurchaseInvoice> ValidateRefInvoiceAsync(Guid invoiceId, Guid supplierId, CancellationToken ct)
    {
        var original = await _db.PurchaseInvoices.SingleOrDefaultAsync(
            i => i.Id == invoiceId && i.CompanyId == _currentUser.CompanyId && !i.IsDeleted, ct)
            ?? throw new AppException("The referenced purchase invoice does not exist.");
        if (original.Status != DocumentStatus.Posted)
            throw new AppException($"Invoice {original.InvoiceNumber} is {original.Status} — only a Posted invoice can be returned against.");
        if (original.SupplierId != supplierId)
            throw new AppException($"'{original.Supplier.Name}' bought {original.InvoiceNumber} — pick that party for the return.");
        return original;
    }

    private async Task RecalculateTotalsAsync(Guid returnId, CancellationToken ct)
    {
        var ret = await _db.PurchaseReturns.Include(r => r.Lines).SingleAsync(r => r.Id == returnId, ct);

        // Same math as PurchaseInvoiceService: discounts reduce the taxable
        // value BEFORE VAT; the whole-bill discount is prorated across lines by
        // their post-line-discount weight so every line's amount stays
        // self-consistent.
        var gross = ret.Lines.Sum(l => l.Quantity * l.Rate);
        var lineDiscounts = ret.Lines.Sum(l => LineDiscountAmount(l.Quantity, l.Rate, l.DiscountType, l.DiscountValue));
        var baseAfterLineDiscount = gross - lineDiscounts;

        var billDiscount = NormalizeDiscountType(ret.DiscountType) == "Rate"
            ? baseAfterLineDiscount * ret.DiscountValue / 100m
            : ret.DiscountValue;
        billDiscount = Math.Min(Math.Max(billDiscount, 0m), Math.Max(baseAfterLineDiscount, 0m));
        billDiscount = Math.Round(billDiscount, 2);

        decimal vat = 0m;
        foreach (var line in ret.Lines)
        {
            var lineBase = line.Quantity * line.Rate;
            var lineDisc = LineDiscountAmount(line.Quantity, line.Rate, line.DiscountType, line.DiscountValue);
            var lineNet = lineBase - lineDisc;
            var share = baseAfterLineDiscount > 0 ? lineNet / baseAfterLineDiscount : (lineNet > 0 ? 1m : 0m);
            var taxable = lineNet - billDiscount * share;
            var lineVat = taxable * line.VatPercent / 100m;
            vat += lineVat;
            line.LineAmount = Math.Round(taxable + lineVat, 2);
        }

        var totalDiscount = Math.Round(lineDiscounts + billDiscount, 2);
        var rawTotal = gross - totalDiscount + Math.Round(vat, 2);
        var roundedTotal = Math.Round(rawTotal, 0, MidpointRounding.AwayFromZero);

        ret.SubTotalAmount = Math.Round(gross, 2);
        ret.DiscountAmount = totalDiscount;
        ret.VatAmount = Math.Round(vat, 2);
        ret.RoundOffAmount = roundedTotal - rawTotal;
        ret.GrandTotalAmount = roundedTotal;
        await _db.SaveChangesAsync(ct);
    }

    private static decimal ComputeLineAmount(decimal quantity, decimal rate, string discountType, decimal discountValue, decimal vatPercent)
    {
        var baseAmount = quantity * rate;
        var taxable = baseAmount - LineDiscountAmount(quantity, rate, discountType, discountValue);
        return Math.Round(taxable + taxable * vatPercent / 100m, 2);
    }

    private static decimal LineDiscountAmount(decimal quantity, decimal rate, string discountType, decimal discountValue)
    {
        if (discountValue <= 0)
            return 0m;
        var baseAmount = quantity * rate;
        if (string.Equals(discountType, "Amount", StringComparison.OrdinalIgnoreCase))
            return Math.Min(discountValue, baseAmount);
        return baseAmount * discountValue / 100m;
    }

    private static (string Type, decimal Value) ResolveLineDiscount(string? discountType, decimal? discountValue, decimal discountPercent)
    {
        if (string.IsNullOrWhiteSpace(discountType))
            return ("Rate", discountPercent);
        return (NormalizeDiscountType(discountType), discountValue ?? 0m);
    }

    private static void ValidateLineNumbers(decimal quantity, decimal rate, string discountType, decimal discountValue, decimal vatPercent)
    {
        if (quantity <= 0)
            throw new AppException("Quantity must be greater than zero.");
        if (rate < 0)
            throw new AppException("Rate can't be negative.");
        if (discountValue < 0)
            throw new AppException("Discount can't be negative.");
        if (string.Equals(discountType, "Rate", StringComparison.OrdinalIgnoreCase) && discountValue > 100)
            throw new AppException("Line discount % must be between 0 and 100.");
        if (vatPercent < 0)
            throw new AppException("Tax % can't be negative.");
    }

    private static void ValidateBillDiscount(string? discountType, decimal discountValue)
    {
        if (discountValue < 0)
            throw new AppException("Bill discount can't be negative.");
        if (string.Equals(discountType, "Rate", StringComparison.OrdinalIgnoreCase) && discountValue > 100)
            throw new AppException("Bill discount % must be between 0 and 100.");
    }

    private async Task<Product> ValidateReturnableProductAsync(Guid productId, CancellationToken ct)
    {
        var product = await _db.Products
            .Include(p => p.UnitConversions)
            .SingleOrDefaultAsync(
                p => p.Id == productId && p.CompanyId == _currentUser.CompanyId && !p.IsDeleted, ct)
            ?? throw new AppException("The selected product does not exist.");
        if (product.ProductType == ProductType.Service)
            throw new AppException($"'{product.Name}' is a Service item — it can't be returned to a supplier.");
        return product;
    }

    /// <summary>The unit of a return line must be either the product's base
    /// unit or one of the product's own conversion units — the same per-product
    /// rule enforced on purchase invoices.</summary>
    private async Task ValidateUnitForProductAsync(Product product, Guid unitId, CancellationToken ct)
    {
        if (unitId == product.UnitId)
            return;

        var hasConversion = await _db.ProductUnitConversions
            .AnyAsync(c => c.ProductId == product.Id && c.UnitId == unitId, ct);
        if (!hasConversion)
            throw new AppException($"'{product.Name}' isn't returned in that unit — add the unit conversion on the product master first.");
    }

    /// <summary>Converts a bulk-unit quantity into the product's base unit
    /// using this product's own conversion table (Factor = how many base units
    /// equal one converted unit). Passes through unchanged without one.</summary>
    private static decimal ConvertToBaseUnit(Product product, Guid unitId, decimal qty)
    {
        if (unitId == product.UnitId)
            return qty;
        var conversion = product.UnitConversions.FirstOrDefault(c => c.UnitId == unitId);
        return conversion is null ? qty : qty * conversion.Factor;
    }

    private static decimal ConvertRateToBaseUnit(Product product, Guid unitId, decimal rate)
    {
        if (unitId == product.UnitId)
            return rate;
        var conversion = product.UnitConversions.FirstOrDefault(c => c.UnitId == unitId);
        return conversion is null ? rate : rate / conversion.Factor;
    }

    private static string NormalizeBillType(string? billType)
        => string.Equals(billType, "Pan", StringComparison.OrdinalIgnoreCase) ? "Pan" : "Vat";

    private static string NormalizeDiscountType(string? discountType)
        => string.Equals(discountType, "Rate", StringComparison.OrdinalIgnoreCase) ? "Rate" : "Amount";

    /// <summary>Returns what the next return number would be on a given date,
    /// without consuming the serial. Self-heals the counter against the returns
    /// actually on file so the preview can never fall behind an existing one.</summary>
    public async Task<NextPurchaseReturnNumberDto> GetNextNumberAsync(DateOnly returnDate, CancellationToken ct = default)
    {
        var fy = await FiscalYearResolver.ResolveAsync(_db, _currentUser.CompanyId, returnDate, ct);
        var counter = await ResolveCounterAsync(fy, ct);
        var serial = counter.LastSerial + 1;
        return new NextPurchaseReturnNumberDto($"DN-{serial}-{fy.Label}", serial, fy.Label);
    }

    /// <summary>Finds (or creates on demand) the per-company, per-fiscal-year
    /// "DN" serial counter and repairs it first whenever it has drifted behind
    /// the highest return serial actually on file — the same self-heal the
    /// "PI" purchase counter uses, so deleting a counter while returns remain
    /// can never stamp duplicate numbers. Healing stays inside the one fiscal
    /// year so the next year's first return still starts at "DN-1".</summary>
    private async Task<BillSerialCounter> ResolveCounterAsync(FiscalYear fy, CancellationToken ct)
    {
        var companyId = _currentUser.CompanyId;
        var counter = await _db.BillSerialCounters
            .SingleOrDefaultAsync(c => c.CompanyId == companyId && c.Key == "DN" && c.FiscalYearId == fy.Id && !c.IsDeleted, ct);
        if (counter is null)
        {
            counter = new BillSerialCounter { CompanyId = companyId, Key = "DN", FiscalYearId = fy.Id, LastSerial = 0 };
            _db.BillSerialCounters.Add(counter);
            await _db.SaveChangesAsync(ct);
        }

        var existing = await _db.PurchaseReturns
            .Where(r => r.CompanyId == companyId && !r.IsDeleted && r.ReturnNumber.StartsWith("DN-")
                && (r.FiscalYearId == fy.Id
                    || (r.FiscalYearId == null && r.ReturnDate >= fy.StartDate && r.ReturnDate <= fy.EndDate)))
            .Select(r => r.ReturnNumber)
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

    /// <summary>Parses "DN-3-83/84" down to its serial.</summary>
    private static int ParseSerial(string returnNumber)
    {
        var m = Regex.Match(returnNumber, @"^DN-(\d+)(?:-\d{2}/\d{2})?$");
        return m.Success && int.TryParse(m.Groups[1].Value, out var serial) ? serial : 0;
    }

    /// <summary>Advances the per-company, per-fiscal-year "DN" serial counter
    /// and returns the next return number ("DN-3-83/84"). The number is stamped
    /// when the draft is created so a saved return always carries its final
    /// number. A purchase return is a debit note, so the document series is "DN".</summary>
    private async Task<string> GenerateNumberAsync(FiscalYear fy, CancellationToken ct)
    {
        var counter = await ResolveCounterAsync(fy, ct);
        counter.LastSerial += 1;
        await _db.SaveChangesAsync(ct);
        return $"DN-{counter.LastSerial}-{fy.Label}";
    }

    private static string? ValidateBsDate(string? returnDateBs)
    {
        if (string.IsNullOrWhiteSpace(returnDateBs))
            return null;
        var trimmed = returnDateBs.Trim();
        if (!Regex.IsMatch(trimmed, @"^\d{4}/\d{2}/\d{2}$"))
            throw new AppException("Return date (Nepali) must be in yyyy/MM/dd format.");
        return trimmed;
    }

    private static void EnsureEditable(PurchaseReturn ret)
    {
        if (ret.Status == DocumentStatus.Cancelled)
            throw new AppException($"Return {ret.ReturnNumber} is Cancelled and cannot be edited.");
    }

    private async Task<PurchaseReturn> GetOwnedAsync(Guid id, CancellationToken ct)
    {
        var ret = await _db.PurchaseReturns
            .Include(r => r.Supplier)
            .Include(r => r.OriginalPurchaseInvoice)
            .Include(r => r.Lines).ThenInclude(l => l.Product).ThenInclude(p => p!.UnitConversions)
            .Include(r => r.Lines).ThenInclude(l => l.Account)
            .Include(r => r.Lines).ThenInclude(l => l.Unit)
            .SingleOrDefaultAsync(r => r.Id == id && r.CompanyId == _currentUser.CompanyId && !r.IsDeleted, ct);
        return ret ?? throw new AppException("Purchase return not found.");
    }

    private static PurchaseReturnDto ToDto(PurchaseReturn r) => new(
        r.Id, r.ReturnNumber, r.SupplierId, r.Supplier.Name, r.OriginalPurchaseInvoiceId,
        r.OriginalPurchaseInvoice?.InvoiceNumber, r.ReturnDate, r.ReturnDateBs, r.BillType, r.Mode.ToString(),
        r.DiscountType, r.DiscountValue, r.Status.ToString(),
        r.SubTotalAmount, r.DiscountAmount, r.VatAmount, r.RoundOffAmount, r.GrandTotalAmount, r.Narration,
        r.Lines.Select(l => new PurchaseReturnLineDto(
            l.Id, l.ProductId, l.Product?.Name, l.AccountId, l.Account?.Name, l.Description, l.UnitId, l.Unit.Name,
            l.Quantity, l.Rate, l.DiscountPercent, l.DiscountType, l.DiscountValue, l.VatPercent, l.LineAmount)).ToList());
}