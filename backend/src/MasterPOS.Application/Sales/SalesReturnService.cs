using MasterPOS.Application.Accounting;
using MasterPOS.Application.Common;
using MasterPOS.Application.Inventory;
using MasterPOS.Application.Utility;
using MasterPOS.Domain.Accounting;
using MasterPOS.Domain.Common;
using MasterPOS.Domain.Core;
using MasterPOS.Domain.Inventory;
using MasterPOS.Domain.Masters;
using MasterPOS.Domain.Sales;
using MasterPOS.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using System.Text.RegularExpressions;

namespace MasterPOS.Application.Sales;

public class SalesReturnService : ISalesReturnService
{
    private readonly MasterPosDbContext _db;
    private readonly ICurrentUserContext _currentUser;
    private readonly IAuditLogger _auditLogger;
    private readonly IBusinessDayService _businessDays;
    private readonly ICbmsService _cbms;
    private readonly IStockValueService _stockValue;

    public SalesReturnService(MasterPosDbContext db, ICurrentUserContext currentUser, IAuditLogger auditLogger,
        IBusinessDayService businessDays, ICbmsService cbms, IStockValueService stockValue)
    {
        _db = db;
        _currentUser = currentUser;
        _auditLogger = auditLogger;
        _businessDays = businessDays;
        _cbms = cbms;
        _stockValue = stockValue;
    }

    private sealed record ReturnedLine(OrderLine OrderLine, decimal Quantity);

    public async Task<IReadOnlyList<BillableSaleDto>> ListBillableAsync(DateOnly date, CancellationToken ct = default)
    {
        var fromUtc = date.ToDateTime(TimeOnly.MinValue, DateTimeKind.Utc);
        var toUtc = date.AddDays(1).ToDateTime(TimeOnly.MinValue, DateTimeKind.Utc);
        var companyId = _currentUser.CompanyId;

        return await _db.Orders
            .Where(o => o.CompanyId == companyId && !o.IsDeleted
                && o.Status == OrderStatus.Paid
                && o.ReturnedAtUtc == null
                && o.ClosedAtUtc != null
                && o.ClosedAtUtc >= fromUtc && o.ClosedAtUtc < toUtc)
            .ForActiveBranch(_currentUser.BranchId, o => o.BranchId)
            .OrderBy(o => o.ClosedAtUtc)
            .Select(o => new BillableSaleDto(
                o.Id,
                o.BillNo ?? o.OrderNumber,
                o.BillType ?? "Vat",
                o.OrderNumber,
                o.ClosedAtUtc!.Value,
                o.Customer != null ? o.Customer.Name : null,
                o.TerminalName,
                o.GrandTotalAmount,
                o.Lines.Count(l => !l.IsDeleted && l.Quantity > 0)))
            .ToListAsync(ct);
    }

    public async Task<ReturnableBillDto> GetReturnableBillAsync(Guid orderId, CancellationToken ct = default)
    {
        var order = await GetOwnedPaidOrderAsync(orderId, includeLines: true, ct);
        var company = await _db.Companies.SingleAsync(c => c.Id == _currentUser.CompanyId, ct);
        return new ReturnableBillDto(
            order.Id, order.OrderNumber, order.BillNo ?? order.OrderNumber, order.BillType ?? "Vat",
            order.ClosedAtUtc!.Value, order.Customer?.Name, order.TerminalName,
            order.SubTotalAmount, order.DiscountAmount, order.VatAmount, order.RoundOffAmount, order.GrandTotalAmount,
            company.VatRatePercent,
            order.Lines.Where(l => l.Quantity > 0).Select(l => new ReturnableBillLineDto(
                l.Id, l.ProductId, l.Product.Name, l.Quantity, l.UnitPrice, l.LineTotalAmount,
                l.Product.IsVatApplicable, l.Product.ProductType.ToString(), l.Product.IsRecipe)).ToList());
    }

    public async Task<NextCreditNoteNumberDto> GetNextCreditNoteNumberAsync(CancellationToken ct = default)
    {
        var fy = await FiscalYearResolver.ResolveCurrentAsync(_db, _currentUser.CompanyId, ct);
        var counter = await ResolveCounterAsync(fy, ct);
        var serial = counter.LastSerial + 1;
        return new NextCreditNoteNumberDto($"CN-{serial}-{fy.Label}", serial, fy.Label);
    }

    public async Task<SalesReturnDto> PostAsync(Guid orderId, string reason, IReadOnlyList<SalesReturnLineRequest>? lines, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(reason))
            throw new AppException("A return reason is required.");
        reason = reason.Trim();

        var order = await _db.Orders
            .Include(o => o.Lines.Where(l => !l.IsDeleted)).ThenInclude(l => l.Product).ThenInclude(p => p.UnitConversions)
            .Include(o => o.Customer)
            .Include(o => o.Payments)
            .SingleOrDefaultAsync(o => o.Id == orderId && o.CompanyId == _currentUser.CompanyId && !o.IsDeleted, ct)
            ?? throw new AppException("Bill not found.");

        await _businessDays.EnsureDateOpenAsync(_currentUser.CompanyId, order.BranchId,
            DateOnly.FromDateTime(DateTime.UtcNow), "Sales returns", ct);
        if (order.Status != OrderStatus.Paid)
            throw new AppException($"Bill {order.BillNo ?? order.OrderNumber} is {order.Status} — only a paid bill can be returned.");
        if (order.ReturnedAtUtc is not null)
            throw new AppException($"Bill {order.BillNo ?? order.OrderNumber} has already been returned.");
        if (await _db.SalesReturns.AnyAsync(r => r.OrderId == order.Id && !r.IsDeleted, ct))
            throw new AppException($"Bill {order.BillNo ?? order.OrderNumber} has already been returned.");

        var returned = BuildReturnedLines(order, lines);
        if (returned.Count == 0)
            throw new AppException("No items selected to return.");

        var company = await _db.Companies.SingleAsync(c => c.Id == _currentUser.CompanyId, ct);
        var totals = ComputeReturnTotals(order, returned, company.VatRatePercent);

        var returnDate = DateOnly.FromDateTime(DateTime.UtcNow);
        var fy = await FiscalYearResolver.ResolveAsync(_db, _currentUser.CompanyId, returnDate, ct);
        var counter = await ResolveCounterAsync(fy, ct);
        counter.LastSerial += 1;

        var ret = new SalesReturn
        {
            // Assigned HERE, not by the database. Id is store-generated
            // (NEWSEQUENTIALID, see SalesConfigurations) with no CLR
            // initializer, so ret.Id is Guid.Empty until SaveChanges runs --
            // yet BuildInwardEntriesAsync below reads it to stamp the ledger
            // rows' ReferenceId. Reading it before the save wrote Guid.Empty
            // into every SalesReturn ledger row (all 32 historical ones), which
            // is why the Stock Ledger could never resolve their credit-note
            // number. Minting it here keeps BOTH invariants this method is
            // built around: warehouses are still validated before anything is
            // written, and everything still commits in ONE SaveChanges.
            Id = Guid.NewGuid(),
            CompanyId = _currentUser.CompanyId,
            BranchId = _currentUser.BranchId ?? order.BranchId,
            CreditNoteNumber = $"CN-{counter.LastSerial}-{fy.Label}",
            OrderId = order.Id,
            ReturnDate = returnDate,
            ReturnDateBs = NepaliDateConverter.ToBsString(returnDate.ToDateTime(TimeOnly.MinValue, DateTimeKind.Utc)),
            Reason = reason,
            BillType = order.BillType ?? "Vat",
            OriginalBillNo = order.BillNo ?? order.OrderNumber,
            CustomerName = order.Customer?.Name,
            CustomerAddress = order.Customer?.Address,
            CustomerPhone = order.Customer?.Phone,
            CustomerVatOrPanNumber = order.Customer?.VatOrPanNumber,
            TerminalName = order.TerminalName,
            SubTotalAmount = totals.SubTotal,
            DiscountAmount = totals.DiscountAmount,
            VatAmount = totals.VatAmount,
            RoundOffAmount = totals.RoundOffAmount,
            GrandTotalAmount = totals.GrandTotalAmount,
            FiscalYearId = fy.Id,
        };
        foreach (var r in returned)
        {
            ret.Lines.Add(new SalesReturnLine
            {
                ProductId = r.OrderLine.ProductId,
                ProductName = r.OrderLine.Product.Name,
                Quantity = r.Quantity,
                UnitPrice = r.OrderLine.UnitPrice,
                LineTotalAmount = Math.Round(r.OrderLine.UnitPrice * r.Quantity, 2),
            });
        }

        // Validate every warehouse up front so a missing default warehouse can
        // never leave a half-posted return (bill stamped returned, no stock in).
        var stockEntries = await BuildInwardEntriesAsync(order, ret.Id, returned, ct);

        _db.SalesReturns.Add(ret);
        _db.StockLedgerEntries.AddRange(stockEntries);
        order.ReturnedAtUtc = DateTime.UtcNow;
        await _db.SaveChangesAsync(ct);

        await PostReversalJournalAsync(order, ret, totals.IsFullBill, ct);

        await _auditLogger.LogAsync("Posted", "Sales.SalesReturns", ret.Id,
            $"posted credit note {ret.CreditNoteNumber} for bill {ret.OriginalBillNo} (Rs. {ret.GrandTotalAmount:0.00}) — {ret.Reason}", ct);

        // Real-time CBMS/IRD e-billing credit-note push (the billreturn API).
        // Same guarantee as OrderService: the return is already persisted and
        // journaled, so a sync failure — even an unexpected one — only records
        // the error for a retry and never fails the credit-note posting.
        try
        {
            var cbms = await _cbms.SyncCreditNoteAsync(ret.Id, ct);
            if (cbms is not null)
            {
                ret.CbmsSynced = cbms.Success;
                ret.CbmsSyncError = cbms.Success ? null : cbms.Error;
                ret.CbmsSyncedAtUtc = cbms.SyncedAtUtc;
                if (!cbms.Success) ret.CbmsRetryCount++;
                await _db.SaveChangesAsync(ct);
            }
        }
        catch (Exception ex)
        {
            ret.CbmsSynced = false;
            ret.CbmsSyncError = ex.Message;
            ret.CbmsSyncedAtUtc = DateTime.UtcNow;
            ret.CbmsRetryCount++;
            await _db.SaveChangesAsync(ct);
        }

        return ToDto(await GetOwnedAsync(ret.Id, ct));
    }

    public async Task<SalesReturnDto> GetAsync(Guid id, CancellationToken ct = default)
        => ToDto(await GetOwnedAsync(id, ct));

    public async Task<IReadOnlyList<SalesReturnDto>> ListAsync(DateOnly? fromDate = null, DateOnly? toDate = null, CancellationToken ct = default)
    {
        var query = _db.SalesReturns
            .Include(r => r.Lines)
            .Where(r => r.CompanyId == _currentUser.CompanyId && !r.IsDeleted)
            .ForActiveBranch(_currentUser.BranchId, r => r.BranchId);
        if (fromDate is { } from) query = query.Where(r => r.ReturnDate >= from);
        if (toDate is { } to) query = query.Where(r => r.ReturnDate <= to);
        var rows = await query.OrderByDescending(r => r.ReturnedAtUtc).ToListAsync(ct);
        return rows.Select(ToDto).ToList();
    }

    /// <summary>Resolves the requested return quantities against the bill's
    /// lines. An empty/null request list means the WHOLE bill is returned;
    /// otherwise each line can be returned in any quantity up to what was
    /// billed (so a partial return picks individual items, a full return just
    /// takes everything).</summary>
    private List<ReturnedLine> BuildReturnedLines(Order order, IReadOnlyList<SalesReturnLineRequest>? lines)
    {
        var output = new List<ReturnedLine>();
        if (lines is null || lines.Count == 0)
        {
            foreach (var ol in order.Lines.Where(l => l.Quantity > 0))
                output.Add(new ReturnedLine(ol, ol.Quantity));
            return output;
        }

        if (lines.GroupBy(l => l.OrderLineId).Any(g => g.Count() > 1))
            throw new AppException("A bill line can appear only once in the return.");
        foreach (var req in lines)
        {
            if (req.Quantity <= 0) continue;
            var ol = order.Lines.FirstOrDefault(l => l.Id == req.OrderLineId)
                ?? throw new AppException("A returned line does not belong to this bill.");
            if (req.Quantity > ol.Quantity)
                throw new AppException($"Cannot return more of '{ol.Product.Name}' than was billed ({ol.Quantity:0.###}).");
            output.Add(new ReturnedLine(ol, req.Quantity));
        }
        return output;
    }

    /// <summary>Prorates the bill's discount and VAT to the returned quantities
    /// using the same VAT-inclusive formula the bill was closed with (see
    /// OrderService.RecalculateTotalsAsync): returned sub-total is the sum of
    /// line price × returned qty, the order-level discount follows the returned
    /// share, VAT is extracted from the returned vatable amount at rate/(100+rate).
    /// Round-off only survives a full-bill return (it belongs to the whole bill,
    /// never to a partial pick).</summary>
    private static (decimal SubTotal, decimal DiscountAmount, decimal VatAmount, decimal RoundOffAmount, decimal GrandTotalAmount, bool IsFullBill) ComputeReturnTotals(
        Order order, IReadOnlyList<ReturnedLine> returned, decimal vatRatePercent)
    {
        var subTotal = Math.Round(returned.Sum(r => r.OrderLine.UnitPrice * r.Quantity), 2);
        var isFullBill = Math.Abs(order.SubTotalAmount - subTotal) < 0.005m;
        var ratio = order.SubTotalAmount > 0 ? subTotal / order.SubTotalAmount : 1m;
        var discount = isFullBill ? order.DiscountAmount : Math.Round(order.DiscountAmount * ratio, 2);
        var vatable = returned.Where(r => r.OrderLine.Product.IsVatApplicable).Sum(r => r.OrderLine.UnitPrice * r.Quantity);
        var vatableDiscount = order.SubTotalAmount > 0 ? Math.Round(order.DiscountAmount * vatable / order.SubTotalAmount, 2) : 0m;
        var vat = Math.Round((vatable - vatableDiscount) * vatRatePercent / (100m + vatRatePercent), 2);
        var roundOff = isFullBill ? order.RoundOffAmount : 0m;
        return (subTotal, discount, vat, roundOff, subTotal - discount + roundOff, isFullBill);
    }

    /// <summary>Mirror of OrderService.DeductStockAsync — returned quantities
    /// go back in. Inventory lines come back directly; Service-Recipe lines
    /// come back as their BOM components (scaled by the returned quantity);
    /// plain Service lines never touch stock.</summary>
    private async Task<List<StockLedgerEntry>> BuildInwardEntriesAsync(Order order, Guid returnId, IReadOnlyList<ReturnedLine> returned, CancellationToken ct)
    {
        var today = DateOnly.FromDateTime(DateTime.UtcNow);
        var entries = new List<StockLedgerEntry>();

        foreach (var r in returned)
        {
            var product = r.OrderLine.Product;
            if (product.ProductType == ProductType.Service && !product.IsRecipe)
                continue;

            if (product.ProductType == ProductType.Service)
            {
                var bomLines = await _db.ProductBoms
                    .Include(b => b.ComponentProduct)
                    .Where(b => b.FinishedProductId == product.Id && !b.IsDeleted)
                    .ToListAsync(ct);
                foreach (var bomLine in bomLines)
                {
                    var warehouseId = bomLine.ComponentProduct.DefaultWarehouseId
                        ?? throw new AppException(
                            $"'{bomLine.ComponentProduct.Name}' has no default warehouse — set one before returning '{product.Name}'.");
                    entries.Add(new StockLedgerEntry
                    {
                        CompanyId = _currentUser.CompanyId,
                        WarehouseId = warehouseId,
                        ProductId = bomLine.ComponentProductId,
                        MovementDate = today,
                        QuantityIn = bomLine.Quantity * r.Quantity,
                        ReferenceType = StockReferenceType.SalesReturn,
                        ReferenceId = returnId,
                        CreatedByUserId = _currentUser.UserId,
                    });
                }
            }
            else
            {
                var warehouseId = product.DefaultWarehouseId
                    ?? throw new AppException($"'{product.Name}' has no default warehouse — set one before returning it.");
                entries.Add(new StockLedgerEntry
                {
                    CompanyId = _currentUser.CompanyId,
                    WarehouseId = warehouseId,
                    ProductId = product.Id,
                    MovementDate = today,
                    QuantityIn = r.Quantity,
                    ReferenceType = StockReferenceType.SalesReturn,
                    ReferenceId = returnId,
                    CreatedByUserId = _currentUser.UserId,
                });
            }
        }

        return entries;
    }

    /// <summary>Puts the returned units back into the FIFO layers and returns
    /// the value they came back at — the same computation
    /// OrderService.ComputeCostOfGoodsSoldAsync makes on the way OUT, just in
    /// reverse: a plain Service line restores nothing, a Recipe line restores
    /// its BOM components, a Consumable was never valued in so it stays out,
    /// and everything else arrives at NextCost (the oldest open layer's rate,
    /// else the product's PurchasePrice for stock that predates the cutover).
    /// The journal is credited with this exact number, so what the sale took
    /// out and what the credit note puts back can never disagree.</summary>
    private async Task<decimal> RestockReturnedAsync(SalesReturn ret, CancellationToken ct)
    {
        var lines = ret.Lines.Where(l => l.Quantity > 0).ToList();
        if (lines.Count == 0) return 0m;

        var productIds = lines.Select(l => l.ProductId).Distinct().ToList();
        var products = await _db.Products
            .Where(p => productIds.Contains(p.Id))
            .ToDictionaryAsync(
                p => p.Id,
                p => new { p.ProductType, p.IsRecipe, p.DefaultWarehouseId, p.Name }, ct);

        var recipeIds = productIds
            .Where(id => products.TryGetValue(id, out var p) && p.ProductType == ProductType.Service && p.IsRecipe)
            .ToList();
        var recipes = recipeIds.Count == 0
            ? new List<ProductBom>()
            : await _db.ProductBoms
                .Include(b => b.ComponentProduct)
                .Where(b => recipeIds.Contains(b.FinishedProductId) && !b.IsDeleted)
                .ToListAsync(ct);

        decimal total = 0m;
        foreach (var line in lines)
        {
            if (!products.TryGetValue(line.ProductId, out var product)) continue;
            if (product.ProductType == ProductType.Consumable) continue;

            if (product.ProductType == ProductType.Service)
            {
                if (!product.IsRecipe) continue;
                foreach (var part in recipes.Where(b => b.FinishedProductId == line.ProductId))
                {
                    var componentWarehouse = part.ComponentProduct.DefaultWarehouseId
                        ?? throw new AppException($"'{part.ComponentProduct.Name}' has no default warehouse — set one before returning '{product.Name}'.");
                    var componentCost = await _stockValue.NextCostAsync(componentWarehouse, part.ComponentProduct.Id, ct);
                    total += await _stockValue.ReceiveAsync(componentWarehouse, part.ComponentProduct.Id,
                        part.Quantity * line.Quantity, componentCost, "SalesReturn", ret.Id, ct);
                }
                continue;
            }

            var warehouseId = product.DefaultWarehouseId
                ?? throw new AppException($"'{product.Name}' has no default warehouse — set one before returning it.");
            var unitCost = await _stockValue.NextCostAsync(warehouseId, line.ProductId, ct);
            total += await _stockValue.ReceiveAsync(warehouseId, line.ProductId,
                line.Quantity, unitCost, "SalesReturn", ret.Id, ct);
        }

        return Math.Round(total, 2);
    }

    /// <summary>Reverses the bill's auto-posted sales journal so the ledger
    /// nets back to zero. A full-bill return mirrors every original line
    /// (Cr Cash/Bank for the refund, Dr Sales Revenue, Dr VAT Payable, Rounding
    /// inverted); a partial return posts a proportional journal — the refund is
    /// scaled across the original payment modes, Sales Revenue and VAT Payable
    /// are reversed for the returned share. The original sale journal is linked
    /// via ReversalEntryId just like a manually voided entry.</summary>
    private async Task PostReversalJournalAsync(Order order, SalesReturn ret, bool isFullBill, CancellationToken ct)
    {
        var saleJournal = await FindSaleJournalAsync(order, ct);
        if (saleJournal is null || saleJournal.Lines.Count == 0) return;

        var stockAccount = await AutopostJournalWriter.GetAccountAsync(_db, _currentUser.CompanyId, "Stock in Hand", AccountType.Asset, ct);
        var cogsAccount = await AutopostJournalWriter.GetAccountAsync(_db, _currentUser.CompanyId, "Cost of Goods Sold", AccountType.Expense, ct);

        // Did the ORIGINAL sale run under perpetual inventory? Only then does
        // it carry a Stock in Hand credit worth reversing. A pre-cutover sale
        // has no such line, and restoring value for units the ledger never
        // valued would invent money — its units come back to the quantity
        // ledger only, exactly as they left it.
        var saleCarriedStock = saleJournal.Lines.Any(l => l.AccountId == stockAccount.Id);

        // Units come back at the rate the next unit would be valued at, so
        // the credit to Stock in Hand is the SAME number the layers gained —
        // layers and ledger move together instead of each drifting.
        var restockValue = 0m;
        if (saleCarriedStock)
            restockValue = await RestockReturnedAsync(ret, ct);

        IReadOnlyList<(Guid AccountId, decimal Debit, decimal Credit, string? Narration)> reversed;
        if (isFullBill)
        {
            var mirrored = saleJournal.Lines
                .Where(l => l.DebitAmount > 0 || l.CreditAmount > 0)
                .Select(l => (
                    AccountId: l.AccountId,
                    Debit: l.CreditAmount,
                    Credit: l.DebitAmount,
                    Narration: (string?)$"Credit note {ret.CreditNoteNumber}: {l.LineNarration}"))
                // The cost pair is being replaced by the FIFO figure below —
                // mirroring it too would post the value twice.
                .Where(l => !saleCarriedStock || (l.AccountId != stockAccount.Id && l.AccountId != cogsAccount.Id))
                .ToList();

            if (saleCarriedStock && restockValue > 0m)
            {
                mirrored.Add((stockAccount.Id, restockValue, 0m, $"Stock restored on {ret.CreditNoteNumber}"));
                mirrored.Add((cogsAccount.Id, 0m, restockValue, "Cost of goods returned"));
            }
            reversed = mirrored;
        }
        else
        {
            var partial = new List<(Guid AccountId, decimal Debit, decimal Credit, string? Narration)>(
                await BuildPartialReversalLinesAsync(order, ret, ct));

            // The proportional reversal only covers money (refund / revenue /
            // VAT). Stock value is per-item, so it goes back separately.
            if (saleCarriedStock && restockValue > 0m)
            {
                partial.Add((stockAccount.Id, restockValue, 0m, $"Stock restored on {ret.CreditNoteNumber}"));
                partial.Add((cogsAccount.Id, 0m, restockValue, "Cost of goods returned"));
            }
            reversed = partial;
        }

        var journalNumber = await AutopostJournalWriter.GenerateJournalNumberAsync(_db, _currentUser.CompanyId, ct);
        var entry = AutopostJournalWriter.BuildEntry(
            _currentUser.CompanyId, order.BranchId, journalNumber,
            isFullBill
                ? $"Credit note {ret.CreditNoteNumber} — {order.BillNo ?? order.OrderNumber} returned"
                : $"Credit note {ret.CreditNoteNumber} — partial return of {order.BillNo ?? order.OrderNumber}",
            reversed, VoucherTypes.CreditNote, ret.CreditNoteNumber);

        saleJournal.ReversalEntryId = entry.Id;
        ret.JournalEntryId = entry.Id;
        _db.JournalEntries.Add(entry);
        await _db.SaveChangesAsync(ct);
        await _auditLogger.LogAsync("Posted", "Accounting.JournalEntries", entry.Id,
            $"auto-posted sales-return journal {journalNumber} (Rs. {ret.GrandTotalAmount:0.00}) against {ret.OriginalBillNo}", ct);
    }

    /// <summary>A proportional reversal for a partial return: the refund is the
    /// returned grand total, split across the same payment-mode accounts the
    /// sale debited (Cash/Bank/Cheques in Hand/Staff Credit/Sundry Debtors), and
    /// Sales Revenue plus VAT Payable are debited for the returned share. No
    /// round-off line — rounding belongs to the whole bill, not a partial pick.
    /// Rounding the per-payment shares can leave a paisa off; the remainder is
    /// dumped on the first non-zero share so the journal always nets to zero.</summary>
    private async Task<IReadOnlyList<(Guid AccountId, decimal Debit, decimal Credit, string? Narration)>> BuildPartialReversalLinesAsync(
        Order order, SalesReturn ret, CancellationToken ct)
    {
        var cashAccount = await AutopostJournalWriter.GetAccountAsync(_db, _currentUser.CompanyId, "Cash", AccountType.Asset, ct);
        var bankAccount = await AutopostJournalWriter.GetAccountAsync(_db, _currentUser.CompanyId, "Bank", AccountType.Asset, ct);
        var chequesInHandAccount = await AutopostJournalWriter.GetAccountAsync(_db, _currentUser.CompanyId, "Cheques in Hand", AccountType.Asset, ct);
        var staffCreditAccount = await AutopostJournalWriter.GetAccountAsync(_db, _currentUser.CompanyId, "Staff Credit Receivable", AccountType.Asset, ct);
        var sundryDebtorsAccount = await AutopostJournalWriter.GetAccountAsync(_db, _currentUser.CompanyId, "Sundry Debtors", AccountType.Asset, ct);
        var salesAccount = await AutopostJournalWriter.GetAccountAsync(_db, _currentUser.CompanyId, "Sales Revenue", AccountType.Income, ct);
        var vatAccount = await AutopostJournalWriter.GetAccountAsync(_db, _currentUser.CompanyId, "VAT Payable", AccountType.Liability, ct);

        var ratio = order.GrandTotalAmount > 0 ? ret.GrandTotalAmount / order.GrandTotalAmount : 0m;
        var credits = new List<(Guid AccountId, decimal Debit, decimal Credit, string? Narration)>();
        foreach (var payment in order.Payments)
        {
            if (payment.Amount <= 0) continue;
            var account = await PaymentModeLedgerService.GetAccountAsync(
                _db, _currentUser.CompanyId, payment.PaymentMode.ToString(),
                payment.PaymentMode == PaymentMode.Cash ? cashAccount
                    : ChequePayment.IsCheque(payment.PaymentMode) ? chequesInHandAccount
                    : payment.PaymentMode == PaymentMode.StaffCredit ? staffCreditAccount
                    : payment.PaymentMode == PaymentMode.Credit ? sundryDebtorsAccount
                    : bankAccount,
                ct);
            credits.Add((account.Id, 0m, Math.Round(payment.Amount * ratio, 2), $"{payment.PaymentMode} refunded"));
        }
        if (credits.Count > 0)
        {
            var credited = credits.Sum(l => l.Credit);
            var remainder = Math.Round(ret.GrandTotalAmount - credited, 2);
            if (remainder != 0m)
            {
                var first = credits[0];
                credits[0] = (first.AccountId, 0m, first.Credit + remainder, first.Narration);
            }
        }

        var lines = new List<(Guid AccountId, decimal Debit, decimal Credit, string? Narration)>(credits);
        var revenue = ret.SubTotalAmount - ret.DiscountAmount - ret.VatAmount;
        if (revenue > 0)
            lines.Add((salesAccount.Id, revenue, 0m, "Returned sales revenue"));
        if (ret.VatAmount > 0)
            lines.Add((vatAccount.Id, ret.VatAmount, 0m, "Sales VAT reversed"));
        return lines;
    }

    private async Task<Order> GetOwnedPaidOrderAsync(Guid id, bool includeLines, CancellationToken ct)
    {
        var query = _db.Orders.AsQueryable();
        if (includeLines)
            query = query.Include(o => o.Lines.Where(l => !l.IsDeleted)).ThenInclude(l => l.Product);
        var order = await query
            .Include(o => o.Customer)
            .SingleOrDefaultAsync(o => o.Id == id && o.CompanyId == _currentUser.CompanyId && !o.IsDeleted, ct);
        if (order is null) throw new AppException("Bill not found.");
        if (order.Status != OrderStatus.Paid)
            throw new AppException($"Bill {order.BillNo ?? order.OrderNumber} is {order.Status} — only a paid bill can be returned.");
        if (order.ReturnedAtUtc is not null
            || await _db.SalesReturns.AnyAsync(r => r.OrderId == order.Id && !r.IsDeleted, ct))
            throw new AppException($"Bill {order.BillNo ?? order.OrderNumber} has already been returned.");
        return order;
    }

    /// <summary>Resolves the original sale journal — via the Order pointer where
    /// present, falling back to a narration match ("Sale &lt;order no&gt; …") so a
    /// bill closed before this link was added still reverses cleanly. Also
    /// back-fills the Order link when it was missing.</summary>
    private async Task<JournalEntry?> FindSaleJournalAsync(Order order, CancellationToken ct)
    {
        if (order.JournalEntryId is not { } journalId)
        {
            var match = await _db.JournalEntries
                .Include(j => j.Lines)
                .SingleOrDefaultAsync(j => j.CompanyId == _currentUser.CompanyId
                    && j.Narration != null && j.Narration.StartsWith($"Sale {order.OrderNumber} "), ct);
            if (match is not null)
            {
                order.JournalEntryId = match.Id;
                await _db.SaveChangesAsync(ct);
            }
            return match;
        }

        return await _db.JournalEntries
            .Include(j => j.Lines)
            .SingleOrDefaultAsync(j => j.Id == journalId, ct);
    }

    /// <summary>Finds (or creates on demand) the per-company, per-fiscal-year
    /// "CN" serial counter and repairs it whenever it has drifted behind the
    /// highest credit-note serial on file. Credit notes use ONE shared sequence
    /// for both SI and TI bills — a return bill is still a return no matter
    /// which kind the original bill was.</summary>
    private async Task<BillSerialCounter> ResolveCounterAsync(FiscalYear fy, CancellationToken ct)
    {
        var companyId = _currentUser.CompanyId;
        var counter = await _db.BillSerialCounters
            .SingleOrDefaultAsync(c => c.CompanyId == companyId && c.Key == "CN" && c.FiscalYearId == fy.Id && !c.IsDeleted, ct);
        if (counter is null)
        {
            counter = new BillSerialCounter { CompanyId = companyId, Key = "CN", FiscalYearId = fy.Id, LastSerial = 0 };
            _db.BillSerialCounters.Add(counter);
            await _db.SaveChangesAsync(ct);
        }

        var existing = await _db.SalesReturns
            .Where(r => r.CompanyId == companyId && !r.IsDeleted && r.CreditNoteNumber.StartsWith("CN-")
                && (r.FiscalYearId == fy.Id
                    || (r.FiscalYearId == null && r.ReturnDate >= fy.StartDate && r.ReturnDate <= fy.EndDate)))
            .Select(r => r.CreditNoteNumber)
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

    /// <summary>Parses "CN-3-83/84" down to its serial.</summary>
    private static int ParseSerial(string creditNoteNumber)
    {
        var m = Regex.Match(creditNoteNumber, @"^CN-(\d+)(?:-\d{2}/\d{2})?$");
        return m.Success && int.TryParse(m.Groups[1].Value, out var serial) ? serial : 0;
    }

    private async Task<SalesReturn> GetOwnedAsync(Guid id, CancellationToken ct)
    {
        var ret = await _db.SalesReturns
            .Include(r => r.Lines).ThenInclude(l => l.Product)
            .SingleOrDefaultAsync(r => r.Id == id && r.CompanyId == _currentUser.CompanyId && !r.IsDeleted, ct);
        return ret ?? throw new AppException("Sales return not found.");
    }

    /// <summary>Atomically increments the credit note's print count and returns
    ///  the count we took. OUTPUT ... INTO a table variable is mandatory (the
    ///  SalesReturns table has an update trigger), and the single UPDATE wins
    ///  outright, so two reprints can never observe the same copy number.
    ///  PrintCount is whitelisted by the append-only trigger, so the bump is
    ///  legal. First print is 1 → no copy label; copy n = count − 1.</summary>
    public async Task<int> RegisterPrintAsync(Guid id, CancellationToken ct = default)
    {
        var count = (await _db.Database
            .SqlQueryRaw<int>(
                "DECLARE @cnt TABLE (Value int); " +
                "UPDATE Sales.SalesReturns SET PrintCount = PrintCount + 1, " +
                "ModifiedAtUtc = SYSUTCDATETIME() " +
                "OUTPUT INSERTED.PrintCount INTO @cnt " +
                "WHERE Id = {0} AND CompanyId = {1} AND IsDeleted = 0; " +
                "SELECT Value FROM @cnt;",
                id, _currentUser.CompanyId)
            .ToListAsync(ct)).SingleOrDefault();
        if (count == 0)
            throw new AppException("Credit note not found.");
        return count;
    }

    private static SalesReturnDto ToDto(SalesReturn r) => new(
        r.Id, r.CreditNoteNumber, r.OrderId, r.ReturnDate, r.ReturnDateBs,
        r.Reason, r.BillType, r.OriginalBillNo, r.CustomerName, r.CustomerAddress,
        r.CustomerPhone, r.CustomerVatOrPanNumber, r.TerminalName,
        r.SubTotalAmount, r.DiscountAmount, r.VatAmount, r.RoundOffAmount, r.GrandTotalAmount,
        r.ReturnedAtUtc,
        r.Lines.Select(l => new SalesReturnLineDto(
            l.Id, l.ProductId, l.ProductName, l.Quantity, l.UnitPrice, l.LineTotalAmount)).ToList(),
        r.CbmsSynced, r.CbmsSyncError);
}