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

namespace MasterPOS.Application.Purchase;

public class PurchaseInvoiceService : IPurchaseInvoiceService
{
    private readonly MasterPosDbContext _db;
    private readonly ICurrentUserContext _currentUser;
    private readonly IAuditLogger _auditLogger;
    private readonly IStockValueService _stockValue;

    public PurchaseInvoiceService(MasterPosDbContext db, ICurrentUserContext currentUser, IAuditLogger auditLogger, IStockValueService stockValue)
    {
        _db = db;
        _currentUser = currentUser;
        _auditLogger = auditLogger;
        _stockValue = stockValue;
    }

    public async Task<PurchaseInvoiceDto> CreateAsync(CreatePurchaseInvoiceRequest request, CancellationToken ct = default)
    {
        var branchId = _currentUser.BranchId
            ?? throw new AppException("Your account has no default branch assigned.");

        var supplier = await _db.Parties.SingleOrDefaultAsync(
            p => p.Id == request.SupplierId && p.CompanyId == _currentUser.CompanyId && !p.IsDeleted, ct)
            ?? throw new AppException("The selected supplier does not exist.");
        if (supplier.PartyType == PartyType.Customer)
            throw new AppException($"'{supplier.Name}' is set up as a Customer, not a Supplier.");

        ValidateBillDiscount(NormalizeDiscountType(request.DiscountType), request.DiscountValue ?? 0m);

        var mode = ResolvePurchaseMode(request.Mode);
        var (ledgerId, subLedgerId) = await ValidateLedgerSelectionAsync(
            mode, request.LedgerAccountId, request.SubLedgerId, ct);

        var fiscalYear = await FiscalYearResolver.ResolveAsync(
            _db, _currentUser.CompanyId, request.InvoiceDate, ct);

        var invoice = new PurchaseInvoice
        {
            CompanyId = _currentUser.CompanyId,
            BranchId = branchId,
            InvoiceNumber = await GenerateNumberAsync(fiscalYear, ct),
            SupplierId = request.SupplierId,
            SupplierReferenceNo = request.SupplierReferenceNo,
            InvoiceDate = request.InvoiceDate,
            InvoiceDateBs = ValidateBsDate(request.InvoiceDateBs),
            BillType = NormalizeBillType(request.BillType),
            Mode = mode,
            LedgerAccountId = ledgerId,
            SubLedgerId = subLedgerId,
            DiscountType = NormalizeDiscountType(request.DiscountType),
            DiscountValue = request.DiscountValue ?? 0m,
            PaymentTerms = request.PaymentTerms,
            Narration = request.Narration,
            Status = DocumentStatus.Draft,
            FiscalYearId = fiscalYear.Id,
        };
        _db.PurchaseInvoices.Add(invoice);
        await _db.SaveChangesAsync(ct);

        return ToDto(await GetOwnedAsync(invoice.Id, ct));
    }

    public async Task<PurchaseInvoiceDto> UpdateHeaderAsync(Guid invoiceId, UpdatePurchaseInvoiceHeaderRequest request, CancellationToken ct = default)
    {
        var invoice = await GetOwnedAsync(invoiceId, ct);
        EnsureEditable(invoice);

        var supplier = await _db.Parties.SingleOrDefaultAsync(
            p => p.Id == request.SupplierId && p.CompanyId == _currentUser.CompanyId && !p.IsDeleted, ct)
            ?? throw new AppException("The selected supplier does not exist.");
        if (supplier.PartyType == PartyType.Customer)
            throw new AppException($"'{supplier.Name}' is set up as a Customer, not a Supplier.");

        ValidateBillDiscount(NormalizeDiscountType(request.DiscountType), request.DiscountValue ?? 0m);

        var mode = ResolvePurchaseMode(request.Mode);
        ValidateModeAgainstLines(mode, invoice.Lines);
        var (ledgerId, subLedgerId) = await ValidateLedgerSelectionAsync(
            mode, request.LedgerAccountId, request.SubLedgerId, ct);

        invoice.SupplierId = request.SupplierId;
        invoice.SupplierReferenceNo = request.SupplierReferenceNo;
        invoice.InvoiceDate = request.InvoiceDate;
        invoice.InvoiceDateBs = ValidateBsDate(request.InvoiceDateBs);
        invoice.BillType = NormalizeBillType(request.BillType);
        invoice.Mode = mode;
        invoice.LedgerAccountId = ledgerId;
        invoice.SubLedgerId = subLedgerId;
        // NB: expense lines each carry their own account (chosen per line in the UI),
        // so the header must NOT re-point them here — doing so would silently undo
        // the per-line selection on every header save.
        invoice.DiscountType = NormalizeDiscountType(request.DiscountType);
        invoice.DiscountValue = request.DiscountValue ?? 0m;
        invoice.PaymentTerms = request.PaymentTerms;
        invoice.Narration = request.Narration;
        await _db.SaveChangesAsync(ct);
        // The whole-bill discount lives on the header, so a change here changes
        // every line's taxable value and the stored totals.
        await RecalculateTotalsAsync(invoiceId, ct);
        await _auditLogger.LogAsync("Updated", "Purchase.PurchaseInvoices", invoice.Id,
            $"updated header of draft invoice {invoice.InvoiceNumber}", ct);

        return ToDto(await GetOwnedAsync(invoiceId, ct));
    }

    public async Task<PurchaseInvoiceDto> GetAsync(Guid id, CancellationToken ct = default)
        => ToDto(await GetOwnedAsync(id, ct));

    public async Task<IReadOnlyList<PurchaseInvoiceDto>> ListAsync(string? status = null, CancellationToken ct = default)
    {
        var query = _db.PurchaseInvoices
            .Include(i => i.Supplier)
            .Include(i => i.LedgerAccount)
            .Include(i => i.SubLedger)
            .Include(i => i.Lines).ThenInclude(l => l.Product)
            .Include(i => i.Lines).ThenInclude(l => l.Account)
            .Include(i => i.Lines).ThenInclude(l => l.Unit)
            .Where(i => i.CompanyId == _currentUser.CompanyId && !i.IsDeleted)
            .ForActiveBranch(_currentUser.BranchId, i => i.BranchId);

        if (!string.IsNullOrWhiteSpace(status))
        {
            if (!Enum.TryParse<DocumentStatus>(status, ignoreCase: true, out var parsed))
                throw new AppException($"Unknown status '{status}'.");
            query = query.Where(i => i.Status == parsed);
        }

        var invoices = await query.OrderByDescending(i => i.InvoiceDate).ToListAsync(ct);
        return invoices.Select(ToDto).ToList();
    }

    public async Task<PurchaseInvoiceDto> AddLineAsync(Guid invoiceId, AddPurchaseInvoiceLineRequest request, CancellationToken ct = default)
    {
        var invoice = await GetOwnedAsync(invoiceId, ct);
        EnsureEditable(invoice);

        // An expense line names ITS OWN ledger — the UI picks it per line, and the
        // line keeps it so returns/printing that read the line stay in step with
        // the journal that posts it. The header pair is only a fallback for older
        // clients that still post one ledger for the whole bill.
        if (request.ProductId is null)
        {
            EnsureLineKindAllowed(invoice.Mode, isExpense: true);
            var effectiveAccount = request.AccountId ?? invoice.SubLedgerId ?? invoice.LedgerAccountId
                ?? throw new AppException("Pick a ledger account for this line.");
            await ValidateExpenseAccountAsync(effectiveAccount, ct);
            // The description is optional: the line's identity is its ledger (or
            // sub-ledger), which the entry screen now shows as the line's item.
            request = request with { AccountId = effectiveAccount };
        }
        else
        {
            EnsureLineKindAllowed(invoice.Mode, isExpense: false);
            var product = await ValidatePurchasableProductAsync(request.ProductId.Value, ct);
            await ValidateUnitForProductAsync(product, request.UnitId, ct);
        }

        var (discountType, discountValue) = ResolveLineDiscount(request.DiscountType, request.DiscountValue, request.DiscountPercent);
        ValidateLineNumbers(request.Quantity, request.Rate, discountType, discountValue, request.VatPercent);

        _db.PurchaseInvoiceLines.Add(new PurchaseInvoiceLine
        {
            PurchaseInvoiceId = invoice.Id,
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

        await RecalculateTotalsAsync(invoiceId, ct);
        return ToDto(await GetOwnedAsync(invoiceId, ct));
    }

    public async Task<PurchaseInvoiceDto> UpdateLineAsync(Guid invoiceId, Guid lineId, UpdatePurchaseInvoiceLineRequest request, CancellationToken ct = default)
    {
        var invoice = await GetOwnedAsync(invoiceId, ct);
        EnsureEditable(invoice);

        var line = invoice.Lines.SingleOrDefault(l => l.Id == lineId)
            ?? throw new AppException("Invoice line not found.");
        if (line.Product is not null)
        {
            await ValidateUnitForProductAsync(line.Product, request.UnitId, ct);
            if (request.AccountId is not null)
                throw new AppException("A product line posts to its own item account — it cannot be pointed at an expense ledger.");
        }
        else
        {
            // An expense line's ledger is picked per line, so a re-pick has to be
            // validated exactly like the original choice. Null means "unchanged".
            if (request.AccountId is Guid accountId && accountId != line.AccountId)
                await ValidateExpenseAccountAsync(accountId, ct);
        }
        var (discountType, discountValue) = ResolveLineDiscount(request.DiscountType, request.DiscountValue, request.DiscountPercent);
        ValidateLineNumbers(request.Quantity, request.Rate, discountType, discountValue, request.VatPercent);

        if (request.AccountId is Guid newAccount)
            line.AccountId = newAccount;
        line.UnitId = request.UnitId;
        line.Quantity = request.Quantity;
        line.Rate = request.Rate;
        line.DiscountType = discountType;
        line.DiscountValue = discountValue;
        line.VatPercent = request.VatPercent;
        line.Description = string.IsNullOrWhiteSpace(request.Description) ? null : request.Description.Trim();
        line.LineAmount = ComputeLineAmount(request.Quantity, request.Rate, discountType, discountValue, request.VatPercent);
        await _db.SaveChangesAsync(ct);

        await RecalculateTotalsAsync(invoiceId, ct);
        return ToDto(await GetOwnedAsync(invoiceId, ct));
    }

    public async Task<PurchaseInvoiceDto> RemoveLineAsync(Guid invoiceId, Guid lineId, CancellationToken ct = default)
    {
        var invoice = await GetOwnedAsync(invoiceId, ct);
        EnsureEditable(invoice);

        var line = invoice.Lines.SingleOrDefault(l => l.Id == lineId)
            ?? throw new AppException("Invoice line not found.");
        _db.PurchaseInvoiceLines.Remove(line);
        await _db.SaveChangesAsync(ct);

        await RecalculateTotalsAsync(invoiceId, ct);
        return ToDto(await GetOwnedAsync(invoiceId, ct));
    }

    public async Task<PurchaseInvoiceDto> PostAsync(Guid invoiceId, CancellationToken ct = default)
    {
        var invoice = await GetOwnedAsync(invoiceId, ct);
        if (invoice.Status == DocumentStatus.Cancelled)
            throw new AppException($"Invoice {invoice.InvoiceNumber} is Cancelled and cannot be posted.");
        if (invoice.Lines.Count == 0)
            throw new AppException("Add at least one item before posting.");

        // An expense line with no ledger would silently fall through to the
        // purchase fallback (Cost of Goods Sold) instead of its own caption.
        // Catch it here rather than let it post wrong.
        if (invoice.Lines.Any(l => l.ProductId is null && l.AccountId is null))
            throw new AppException("Every non-trading line needs a ledger account — pick one on the line before posting.");

        // Re-posting an already-Posted invoice (edits now allowed on posted
        // documents) must first reverse the prior stock movement and the auto
        // journal so neither is applied twice.
        if (invoice.Status == DocumentStatus.Posted)
        {
            var oldStock = await _db.StockLedgerEntries
                .Where(e => e.ReferenceType == StockReferenceType.PurchaseInvoice && e.ReferenceId == invoice.Id)
                .ToListAsync(ct);
            _db.StockLedgerEntries.RemoveRange(oldStock);

            if (invoice.JournalEntryId is Guid journalId)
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
        foreach (var line in invoice.Lines)
        {
            // A NonTrading (expense-account) line is a pure payable — it has no
            // product, no warehouse and no stock side; its amount is posted to
            // its own expense ledger by the journal. Trading lines behave as
            // before (stocked or Consumable).
            if (line.Product is not { } product)
                continue;

            // A Consumable is purchased but never stocked: it posts the purchase
            // expense to the P&L and shows in purchase reports, yet it must not
            // create a StockLedgerEntry (so stock balances/summaries stay clean)
            // and must not require a default warehouse.
            if (product.ProductType != ProductType.Consumable)
            {
                var warehouseId = product.DefaultWarehouseId
                    ?? throw new AppException($"'{product.Name}' has no default warehouse — set one before posting this invoice.");
                // A line bought in a bulk unit (a carton of 12) is received into stock in the
                // product's own base unit (a piece) using THIS product's own conversion table
                // (1 carton of this product = 12 packets); without a matching conversion the
                // quantity passes through unchanged. Conversions are per-product precisely so
                // a carton can hold 12 packets for one item but 6 for another.
                var receiveQty = ConvertToBaseUnit(product, line.UnitId, line.Quantity);
                _db.StockLedgerEntries.Add(new StockLedgerEntry
                {
                    CompanyId = _currentUser.CompanyId,
                    WarehouseId = warehouseId,
                    ProductId = product.Id,
                    MovementDate = today,
                    QuantityIn = receiveQty,
                    ReferenceType = StockReferenceType.PurchaseInvoice,
                    ReferenceId = invoice.Id,
                    CreatedByUserId = _currentUser.UserId,
                });
            }

            // Same reasoning as OpeningStockService: stock valuation prices
            // every unit at the product's own PurchasePrice, and this line's
            // Rate is often the first real cost ever entered for a product
            // that was created with none. Only fills in a zero/unset price —
            // never overwrites a price someone deliberately set, on this or
            // any later purchase. With a conversion in place the per-bulk-unit
            // rate becomes a per-stock-unit rate (Rs.120 per carton of 12 →
            // Rs.10 per piece).
            if (line.Rate > 0 && product.PurchasePrice == 0)
                product.PurchasePrice = ConvertRateToBaseUnit(product, line.UnitId, line.Rate);
        }

        invoice.Status = DocumentStatus.Posted;
        await _db.SaveChangesAsync(ct);
        await _auditLogger.LogAsync("Posted", "Purchase.PurchaseInvoices", invoice.Id,
            $"posted invoice {invoice.InvoiceNumber} (Rs. {invoice.GrandTotalAmount:0.00})", ct);
        invoice.JournalEntryId = await PostPurchaseJournalAsync(invoice, ct);
        await _db.SaveChangesAsync(ct);
        return ToDto(await GetOwnedAsync(invoiceId, ct));
    }

    /// <summary>
    /// Turns a posted invoice into one immediately-posted journal entry:
    /// each stocked trading line debits Stock in Hand (perpetual inventory —
    /// the value sits on the balance sheet until the item sells), each
    /// Consumable trading line debits Cost of Goods Sold (bought but never
    /// stocked, so it is an expense the moment it lands), each NonTrading
    /// line debits the invoice's ledger (or its chosen sub-ledger), Input VAT
    /// debits the recoverable tax, round-off is applied to a Rounding account,
    /// and Sundry Creditors is credited for the grand total the supplier is
    /// owed. Payments made against it later belong to the cash book, not here.
    /// </summary>
    private async Task<Guid> PostPurchaseJournalAsync(PurchaseInvoice invoice, CancellationToken ct)
    {
        // Perpetual model (decision 11/26/2026): purchases never reach the
        // P&L — stock does, at cost of sale. Stocked lines (anything that
        // is not a Consumable, the exact test PostAsync uses to decide
        // whether a StockLedgerEntry is written) go to Stock in Hand.
        var stockAccount = await AutopostJournalWriter.GetAccountAsync(_db, _currentUser.CompanyId, "Stock in Hand", AccountType.Asset, ct);
        var purchaseAccount = await AutopostJournalWriter.GetAccountAsync(_db, _currentUser.CompanyId, "Cost of Goods Sold", AccountType.Expense, ct);
        var inputVatAccount = await AutopostJournalWriter.GetAccountAsync(_db, _currentUser.CompanyId, "Input VAT", AccountType.Asset, ct);
        var roundingAccount = await AutopostJournalWriter.GetAccountAsync(_db, _currentUser.CompanyId, "Rounding", AccountType.Income, ct);
        var payableAccount = await AutopostJournalWriter.GetAccountAsync(_db, _currentUser.CompanyId, "Sundry Creditors", AccountType.Liability, ct);

        // Each expense line already names its own leaf account (the UI picks ledger
        // then sub-ledger per line), so that is what it posts to. The header pair is
        // only a fallback for a line saved by an older client; its sub-ledger is
        // stamped as the Sub tag so the Ledger Report can break the head down.
        var headerAccount = invoice.SubLedgerId ?? invoice.LedgerAccountId;
        var headerSubLedger = invoice.SubLedgerId is Guid sl ? sl : (Guid?)null;

        var netPurchases = invoice.SubTotalAmount - invoice.DiscountAmount;
        var lines = new List<(Guid AccountId, Guid? SubLedgerId, decimal Debit, decimal Credit, string? Narration)>();

        // Split the (post-discount) taxable net across the destination accounts —
        // stocked trading lines to Stock in Hand, Consumable trading lines to
        // Cost of Goods Sold (bought, never stocked), NonTrading lines to the
        // header ledger (or the account a legacy line names). The whole-bill
        // discount is prorated by each line's post-line-discount weight (exactly
        // how RecalculateTotalsAsync applies it), then the rounding tail is
        // folded into the stock bucket so the debits always sum to the same
        // netPurchases the single-line journal used.
        static bool IsStocked(Product? product) => product is not null && product.ProductType != ProductType.Consumable;
        var lineNets = invoice.Lines
            .Select(l => (Target: l.ProductId is null
                    ? (Account: l.AccountId ?? headerAccount ?? purchaseAccount.Id, Sub: headerSubLedger)
                    : (Account: IsStocked(l.Product) ? stockAccount.Id : purchaseAccount.Id, Sub: (Guid?)null),
                Net: l.Quantity * l.Rate - LineDiscountAmount(l.Quantity, l.Rate, l.DiscountType, l.DiscountValue)))
            .ToList();
        var baseAfterLineDiscount = lineNets.Sum(x => x.Net);
        var billDiscount = invoice.DiscountAmount - invoice.Lines.Sum(l => LineDiscountAmount(l.Quantity, l.Rate, l.DiscountType, l.DiscountValue));
        var scale = baseAfterLineDiscount > 0m ? 1m - billDiscount / baseAfterLineDiscount : 0m;

        // Key on account+sub-ledger so a Mixed bill can send some lines to one
        // sub-ledger and others to another without merging them.
        var buckets = new Dictionary<(Guid Account, Guid? Sub), decimal>();
        foreach (var item in lineNets)
        {
            var key = (item.Target.Account, item.Target.Sub);
            buckets[key] = buckets.GetValueOrDefault(key) + item.Net * scale;
        }

        var netLines = buckets.Select(b => (Account: b.Key.Account, Sub: b.Key.Sub, Amount: Math.Round(b.Value, 2))).ToList();
        var debitSum = netLines.Sum(l => l.Amount);
        var tail = netPurchases - debitSum;
        if (tail != 0m)
        {
            var fallbackIdx = netLines.FindIndex(l => l.Account == stockAccount.Id);
            if (fallbackIdx < 0) fallbackIdx = netLines.FindIndex(l => l.Account == purchaseAccount.Id);
            if (fallbackIdx < 0) fallbackIdx = netLines.Count - 1;
            netLines[fallbackIdx] = (netLines[fallbackIdx].Account, netLines[fallbackIdx].Sub, netLines[fallbackIdx].Amount + tail);
        }

        // FIFO (decision 11/26/2026): every stocked line's share — the same
        // prorated value the journal debits — becomes a receipt layer, and the
        // LAST one absorbs the rounding tail so the layers sum to the stock
        // bucket to the paisa. Stock in Hand and Σ layers then move together
        // by construction rather than by hope.
        var stockBucket = netLines.Where(l => l.Account == stockAccount.Id).Sum(l => l.Amount);
        var invoiceLines = invoice.Lines.ToList(); // ICollection has no indexer; same order as lineNets
        var receipts = new List<(Guid WarehouseId, Guid ProductId, decimal Quantity, decimal Value)>();
        for (var i = 0; i < invoiceLines.Count; i++)
        {
            var line = invoiceLines[i];
            if (line.Product is not { } stocked || !IsStocked(stocked) || stocked.DefaultWarehouseId is not Guid warehouseId)
                continue;
            receipts.Add((warehouseId, stocked.Id,
                ConvertToBaseUnit(stocked, line.UnitId, line.Quantity),
                Math.Round(lineNets[i].Net * scale, 2)));
        }
        if (receipts.Count > 0)
        {
            var earlier = receipts.Take(receipts.Count - 1).Sum(r => r.Value);
            var last = receipts[^1];
            receipts[^1] = (last.WarehouseId, last.ProductId, last.Quantity, Math.Round(stockBucket - earlier, 2));
        }

        foreach (var (account, sub, amount) in netLines)
        {
            if (amount == 0m) continue;
            var narration = account == stockAccount.Id
                ? "Stock received for resale"
                : account == purchaseAccount.Id
                    ? "Purchases for resale / consumption"
                    : "Non-trading purchase (expense)";
            lines.Add((account, sub, amount, 0m, narration));
        }

        // A line must carry exactly one non-zero side (CK_JournalEntryLines_OneSided),
        // so a zero-valued component — e.g. a 0% VAT line — contributes no line.
        if (invoice.VatAmount != 0m)
            lines.Add((inputVatAccount.Id, null, invoice.VatAmount, 0m, "Input VAT (recoverable)"));
        if (invoice.GrandTotalAmount != 0m)
            lines.Add((payableAccount.Id, null, 0m, invoice.GrandTotalAmount, "Amount payable to supplier"));
        if (invoice.RoundOffAmount != 0m)
            lines.Add(invoice.RoundOffAmount > 0
                ? (roundingAccount.Id, null, invoice.RoundOffAmount, 0m, "Round-off uplift paid")
                : (roundingAccount.Id, null, 0m, -invoice.RoundOffAmount, "Round-off reduction received"));

        var journalNumber = await AutopostJournalWriter.GenerateJournalNumberAsync(_db, _currentUser.CompanyId, ct);
        var entry = AutopostJournalWriter.BuildEntryWithSubLedgers(
            _currentUser.CompanyId, invoice.BranchId, journalNumber,
            $"Purchase {invoice.InvoiceNumber} — {invoice.Lines.Sum(l => l.Quantity)} item(s)", lines,
            VoucherTypes.Purchase, invoice.InvoiceNumber);
        _db.JournalEntries.Add(entry);
        await _db.SaveChangesAsync(ct);

        // The layers are written against the very values just debited above.
        foreach (var (warehouseId, productId, quantity, value) in receipts)
        {
            if (quantity <= 0m || value <= 0m) continue;
            await _stockValue.ReceiveAsync(warehouseId, productId, quantity,
                Math.Round(value / quantity, 6), "PurchaseInvoice", invoice.Id, ct);
        }

        await _auditLogger.LogAsync("Posted", "Accounting.JournalEntries", entry.Id,
            $"auto-posted purchase journal {journalNumber} (Rs. {invoice.GrandTotalAmount:0.00})", ct);
        return entry.Id;
    }

    public async Task<PurchaseInvoiceDto> CancelAsync(Guid invoiceId, CancellationToken ct = default)
    {
        var invoice = await GetOwnedAsync(invoiceId, ct);
        if (invoice.Status != DocumentStatus.Draft)
            throw new AppException(
                $"Invoice {invoice.InvoiceNumber} is {invoice.Status} — only a Draft invoice can be cancelled directly. " +
                "Use a Purchase Return to reverse a Posted one.");

        invoice.Status = DocumentStatus.Cancelled;
        await _db.SaveChangesAsync(ct);
        await _auditLogger.LogAsync("Cancelled", "Purchase.PurchaseInvoices", invoice.Id, $"cancelled invoice {invoice.InvoiceNumber}", ct);
        return ToDto(invoice);
    }

    public async Task<PurchaseInvoiceDto> RecordPaymentAsync(Guid invoiceId, RecordPurchasePaymentRequest request, CancellationToken ct = default)
    {
        var invoice = await GetOwnedAsync(invoiceId, ct);
        if (invoice.Status != DocumentStatus.Posted)
            throw new AppException($"Invoice {invoice.InvoiceNumber} must be Posted before recording a payment against it.");
        if (request.Amount <= 0)
            throw new AppException("Payment amount must be greater than zero.");

        var remaining = invoice.GrandTotalAmount - invoice.AmountPaid;
        if (request.Amount > remaining)
            throw new AppException($"Payment of Rs. {request.Amount:0.00} exceeds the remaining balance of Rs. {remaining:0.00}.");

        // A cheque-mode payment records the instrument on the invoice so the
        // open "Cheques in Hand" exposure against this supplier stays visible
        // until the cheque is cleared/deposited. Multiple payments overwrite
        // the detail to reflect the latest one.
        var mode = string.IsNullOrWhiteSpace(request.PaymentMode)
            ? PaymentMode.BankTransfer
            : Enum.TryParse<PaymentMode>(request.PaymentMode, ignoreCase: true, out var parsed)
                ? parsed
                : throw new AppException($"Unknown payment mode '{request.PaymentMode}'.");

        // Purchase settles a supplier, so the billing-only modes must never reach
        // Accounting.PartyPayments — its CHECK constraint rejects StaffCredit and
        // Credit, and the raw SqlException that follows is useless to the operator.
        if (mode is not (PaymentMode.Cash or PaymentMode.Card or PaymentMode.ESewa or PaymentMode.Khalti
            or PaymentMode.BankTransfer or PaymentMode.Fonepay or PaymentMode.Cheque or PaymentMode.Pdc))
            throw new AppException($"'{request.PaymentMode ?? mode.ToString()}' is not a valid purchase payment mode. Use Cash, Cheque, PDC or Bank.");

        if (ChequePayment.IsCheque(mode))
        {
            var (bankName, chequeNumber, chequeDate) = ChequePayment.Validate(
                mode, request.ChequeBankName, request.ChequeNumber, request.ChequeDate);
            if (mode == PaymentMode.Pdc && chequeDate is not null && chequeDate <= invoice.InvoiceDate)
                throw new AppException("A post-dated cheque's cheque date must be after the invoice date.");
            invoice.ChequeBankName = bankName;
            invoice.ChequeNumber = chequeNumber;
            invoice.ChequeDate = chequeDate;
        }
        else
        {
            invoice.ChequeBankName = null;
            invoice.ChequeNumber = null;
            invoice.ChequeDate = null;
        }

        // The payment is ledgered in two places so the party ledger, the
        // payment-entry list and the cash/bank books all agree with the
        // invoice's own running AmountPaid:
        //  - an Accounting.PartyPayments "Payment Entry" row (PaymentDate is the
        //    recording date; the audit interceptor stamps CreatedAtUtc /
        //    CreatedByUserId so "when" and "paid by" are never lost);
        //  - an immediate auto-posted journal — Dr Sundry Creditors, Cr Cash
        //    (for a Cash payment) or Cr Bank (every other mode except an issued
        //    Cheque/Pdc, which parks in the Cr "Cheques Issued" liability until
        //    the bank honours it) — so the supplier's liability on the books
        //    falls the moment the money leaves.
        var payableAccount = await AutopostJournalWriter.GetAccountAsync(_db, _currentUser.CompanyId, "Sundry Creditors", AccountType.Liability, ct);
        var cashAccount = await AutopostJournalWriter.GetAccountAsync(_db, _currentUser.CompanyId, "Cash", AccountType.Asset, ct);
        var bankAccount = await AutopostJournalWriter.GetAccountAsync(_db, _currentUser.CompanyId, "Bank", AccountType.Asset, ct);
        var chequesIssuedAccount = await AutopostJournalWriter.GetAccountAsync(_db, _currentUser.CompanyId, "Cheques Issued", AccountType.Liability, ct);

        // A "Bank" payment may name the exact bank ledger the money left from;
        // every other mode falls back to the per-mode account pin (Settings →
        // Payment Modes) and then the heuristic — Cash → Cash, a cheque →
        // Cheques Issued, everything else → Bank.
        ChartOfAccount cashOutAccount;
        if (mode == PaymentMode.BankTransfer && request.BankAccountId is { } bankAccountId)
        {
            var pickedBank = await _db.ChartOfAccounts.AsNoTracking()
                .FirstOrDefaultAsync(a => a.Id == bankAccountId && a.CompanyId == _currentUser.CompanyId, ct)
                ?? throw new AppException("The selected bank account was not found.");
            if (pickedBank.IsGroup || pickedBank.AccountType != AccountType.Asset)
                throw new AppException("Choose a bank ledger account (a leaf Asset account).");
            cashOutAccount = pickedBank;
        }
        else
        {
            cashOutAccount = await PaymentModeLedgerService.GetAccountAsync(
                _db, _currentUser.CompanyId, mode.ToString(),
                mode == PaymentMode.Cash ? cashAccount
                    : ChequePayment.IsCheque(mode) ? chequesIssuedAccount
                    : bankAccount,
                ct);
        }

        var payment = new PartyPayment
        {
            CompanyId = _currentUser.CompanyId,
            BranchId = invoice.BranchId,
            PartyId = invoice.SupplierId,
            Direction = PartyPaymentDirection.Paid,
            Amount = request.Amount,
            PaymentMode = mode,
            VoucherNumber = await AutopostJournalWriter.GeneratePartyPaymentVoucherNumberAsync(_db, _currentUser.CompanyId, PartyPaymentDirection.Paid, ct),
            ReferenceType = PartyPaymentReferenceType.PurchaseInvoice,
            ReferenceId = invoice.Id,
            PaymentDate = DateOnly.FromDateTime(DateTime.UtcNow),
            Narration = $"Payment against {invoice.InvoiceNumber}",
            ChequeBankName = invoice.ChequeBankName,
            ChequeNumber = invoice.ChequeNumber,
            ChequeDate = invoice.ChequeDate,
            CreatedByUserId = _currentUser.UserId,
        };
        _db.PartyPayments.Add(payment);

        var journalNumber = await AutopostJournalWriter.GenerateJournalNumberAsync(_db, _currentUser.CompanyId, ct);
        var entry = AutopostJournalWriter.BuildEntry(
            _currentUser.CompanyId, invoice.BranchId, journalNumber,
            $"Payment against {invoice.InvoiceNumber} — {mode}",
            new List<(Guid AccountId, decimal Debit, decimal Credit, string? Narration)>
            {
                (payableAccount.Id, request.Amount, 0m, $"Vendor payment — {invoice.InvoiceNumber}"),
                (cashOutAccount.Id, 0m, request.Amount, $"{mode} paid"),
            },
            VoucherTypes.Payment, payment.VoucherNumber);
        _db.JournalEntries.Add(entry);

        invoice.AmountPaid += request.Amount;
        await _db.SaveChangesAsync(ct);
        await _auditLogger.LogAsync("Created", "Accounting.PartyPayments", payment.Id,
            $"recorded Paid payment of Rs. {payment.Amount:0.00} for '{invoice.Supplier.Name}' against {invoice.InvoiceNumber}", ct);
        await _auditLogger.LogAsync("Posted", "Accounting.JournalEntries", entry.Id,
            $"auto-posted payment journal {journalNumber} (Rs. {request.Amount:0.00})", ct);
        return ToDto(invoice);
    }

    private async Task RecalculateTotalsAsync(Guid invoiceId, CancellationToken ct)
    {
        var invoice = await _db.PurchaseInvoices.Include(i => i.Lines).SingleAsync(i => i.Id == invoiceId, ct);

        // Discounts reduce the taxable value BEFORE VAT, never after (the same
        // principle the sales side follows). Line discounts come off each line's
        // own gross; the whole-bill discount then comes off the remaining
        // discounted gross, prorated across lines by their post-line-discount
        // weight so every line's stored amount stays self-consistent.
        var gross = invoice.Lines.Sum(l => l.Quantity * l.Rate);
        var lineDiscounts = invoice.Lines.Sum(l => LineDiscountAmount(l.Quantity, l.Rate, l.DiscountType, l.DiscountValue));
        var baseAfterLineDiscount = gross - lineDiscounts;

        var billDiscount = NormalizeDiscountType(invoice.DiscountType) == "Rate"
            ? baseAfterLineDiscount * invoice.DiscountValue / 100m
            : invoice.DiscountValue;
        billDiscount = Math.Min(Math.Max(billDiscount, 0m), Math.Max(baseAfterLineDiscount, 0m));
        billDiscount = Math.Round(billDiscount, 2);

        decimal vat = 0m;
        foreach (var line in invoice.Lines)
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

        invoice.SubTotalAmount = Math.Round(gross, 2);
        invoice.DiscountAmount = totalDiscount;
        invoice.VatAmount = Math.Round(vat, 2);
        invoice.RoundOffAmount = roundedTotal - rawTotal;
        invoice.GrandTotalAmount = roundedTotal;
        if (invoice.AmountPaid > roundedTotal)
            throw new AppException(
                $"The new total (Rs. {roundedTotal:0.00}) is below the Rs. {invoice.AmountPaid:0.00} already paid on this invoice — remove those payments before lowering the bill.");
        await _db.SaveChangesAsync(ct);
    }

    private static decimal ComputeLineAmount(decimal quantity, decimal rate, string discountType, decimal discountValue, decimal vatPercent)
    {
        var baseAmount = quantity * rate;
        var taxable = baseAmount - LineDiscountAmount(quantity, rate, discountType, discountValue);
        return Math.Round(taxable + taxable * vatPercent / 100m, 2);
    }

    /// <summary>The rupee value of one line's discount, caped at the line's own
    /// gross. "Rate" takes a percent of the gross, "Amount" is a flat sum.</summary>
    private static decimal LineDiscountAmount(decimal quantity, decimal rate, string discountType, decimal discountValue)
    {
        if (discountValue <= 0)
            return 0m;
        var baseAmount = quantity * rate;
        if (string.Equals(discountType, "Amount", StringComparison.OrdinalIgnoreCase))
            return Math.Min(discountValue, baseAmount);
        return baseAmount * discountValue / 100m;
    }

    /// <summary>Trailing DiscountType/DiscountValue are the modern contract; a
    /// caller still sending only the legacy DiscountPercent is treated as
    /// "Rate" with that percent.</summary>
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

    private static PurchaseInvoiceMode ResolvePurchaseMode(string? mode)
    {
        if (string.IsNullOrWhiteSpace(mode) || string.Equals(mode, "Trading", StringComparison.OrdinalIgnoreCase))
            return PurchaseInvoiceMode.Trading;
        if (Enum.TryParse<PurchaseInvoiceMode>(mode, ignoreCase: true, out var parsed))
            return parsed;
        throw new AppException($"Unknown purchase mode '{mode}' — expected Trading, NonTrading or Mixed.");
    }

    /// <summary>Whether one line kind is permitted under the invoice's mode:
    /// Trading accepts only product lines, NonTrading only expense-account
    /// lines, Mixed accepts both.</summary>
    private static void EnsureLineKindAllowed(PurchaseInvoiceMode mode, bool isExpense)
    {
        if (mode == PurchaseInvoiceMode.Trading && isExpense)
            throw new AppException("This is a Trading purchase — Expense-ledger lines aren't allowed. Switch the invoice to Non-Trading or Mixed at the top first.");
        if (mode == PurchaseInvoiceMode.NonTrading && !isExpense)
            throw new AppException("This is a Non-Trading purchase — product lines aren't allowed. Switch the invoice to Trading or Mixed at the top first.");
    }

    /// <summary>Changing a draft's mode must not orphan its existing lines.</summary>
    private static void ValidateModeAgainstLines(PurchaseInvoiceMode mode, IEnumerable<PurchaseInvoiceLine> lines)
    {
        foreach (var line in lines)
        {
            var isExpense = line.AccountId is not null;
            if (isExpense && mode == PurchaseInvoiceMode.Trading)
                throw new AppException("This invoice already has expense lines, so it can't be switched to Trading — use Mixed instead.");
            if (!isExpense && mode == PurchaseInvoiceMode.NonTrading)
                throw new AppException("This invoice already has product lines, so it can't be switched to Non-Trading — use Mixed instead.");
        }
    }

    /// <summary>Ledger Account + Sub Ledger for the invoice header.
    ///
    /// Each expense LINE names its own ledger, so the invoice-level ledger is now
    /// optional for Non-trading and Mixed: every such line is validated against a
    /// real leaf expense account when it is added (see ValidateExpenseAccountAsync)
    /// and the journal posts line by line. The header pair is still accepted so
    /// older clients keep working, and is used purely as a FALLBACK — it is never
    /// written onto existing lines, so a line that names its own account always
    /// keeps it and a line with no account at all cannot be posted.
    ///
    /// When a header pair IS supplied it is held to the old rules: the ledger must
    /// be an Expense account, and the sub-ledger — optional — must be a child of
    /// it, so the Ledger Report can break a head down without guessing a hierarchy.
    ///
    /// A pure Trading invoice posts line by line, so an invoice-level ledger is
    /// rejected there rather than silently ignored — accepting it would look
    /// saved while doing nothing.
    /// </summary>
    private async Task<(Guid? LedgerId, Guid? SubId)> ValidateLedgerSelectionAsync(
        PurchaseInvoiceMode mode, Guid? ledgerId, Guid? subLedgerId, CancellationToken ct)
    {
        var needsLedger = mode is PurchaseInvoiceMode.NonTrading or PurchaseInvoiceMode.Mixed;

        if (!needsLedger)
        {
            if (ledgerId is not null || subLedgerId is not null)
                throw new AppException("A Trading purchase posts each line to its own account — the invoice ledger only applies to a Non-trading or Mixed purchase.");
            return (null, null);
        }

        if (subLedgerId is not null && ledgerId is null)
            throw new AppException("Pick the ledger account the sub-ledger belongs under.");

        if (ledgerId is not Guid ledger)
            return (null, null);

        var account = await _db.ChartOfAccounts
            .SingleOrDefaultAsync(a => a.Id == ledger && a.CompanyId == _currentUser.CompanyId && !a.IsDeleted, ct)
            ?? throw new AppException("The selected ledger account does not exist.");
        if (account.AccountType != AccountType.Expense)
            throw new AppException($"'{account.Name}' is not an Expense ledger — a non-trading purchase must post to an expense ledger.");

        if (subLedgerId is not Guid sub)
            return (ledger, null);

        var subAccount = await _db.ChartOfAccounts
            .SingleOrDefaultAsync(a => a.Id == sub && a.CompanyId == _currentUser.CompanyId && !a.IsDeleted, ct)
            ?? throw new AppException("The selected sub-ledger does not exist.");
        if (subAccount.IsGroup)
            throw new AppException($"'{subAccount.Name}' is a group account — pick a leaf sub-ledger.");
        if (subAccount.ParentAccountId != ledger)
            throw new AppException($"'{subAccount.Name}' isn't a sub-ledger of '{account.Name}' — pick one of its child accounts, or leave the sub-ledger blank.");
        return (ledger, sub);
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

    private async Task<Product> ValidatePurchasableProductAsync(Guid productId, CancellationToken ct)
    {
        var product = await _db.Products
            .Include(p => p.UnitConversions)
            .SingleOrDefaultAsync(
                p => p.Id == productId && p.CompanyId == _currentUser.CompanyId && !p.IsDeleted, ct)
            ?? throw new AppException("The selected product does not exist.");

        // Inventory and Raw are stocked purchases. Consumable is also purchasable
        // (its purchase hits the P&L and purchase reports) but it is NON-stocked —
        // posting creates no stock movement, so it never appears in inventories.
        // A Service (including Service-Recipes) is built from its BOM or is a
        // non-stock line — you never buy it directly. See Product's class remarks.
        if (product.ProductType == ProductType.Service)
            throw new AppException($"'{product.Name}' is a Service item — it can't be purchased directly.");

        return product;
    }

    /// <summary>The unit of a purchase line must be either the product's base
    /// unit or one of the product's own conversion units — a merchant can only
    /// buy in units the product master actually allows (so the same carton can
    /// be 12 packets for one item and 6 for another). No arbitrary units.
    /// Conversion rows are read straight from the table: Product.UnitConversions
    /// is pre-initialised to an empty collection, so it can never be used to
    /// detect an unloaded navigation (it would silently report "no conversions").</summary>
    private async Task ValidateUnitForProductAsync(Product product, Guid unitId, CancellationToken ct)
    {
        if (unitId == product.UnitId)
            return;

        var hasConversion = await _db.ProductUnitConversions
            .AnyAsync(c => c.ProductId == product.Id && c.UnitId == unitId, ct);
        if (!hasConversion)
            throw new AppException($"'{product.Name}' isn't sold in that unit — add the unit conversion on the product master first.");
    }

    /// <summary>Converts a quantity expressed in a bulk unit into the product's
    /// base unit using this product's own conversion table (Factor = how many
    /// base units equal one converted unit). Without a conversion it passes the
    /// quantity through unchanged.</summary>
    private static decimal ConvertToBaseUnit(Product product, Guid unitId, decimal qty)
    {
        if (unitId == product.UnitId)
            return qty;
        var conversion = product.UnitConversions.FirstOrDefault(c => c.UnitId == unitId);
        return conversion is null ? qty : qty * conversion.Factor;
    }

    /// <summary>Per-unit rate → per-base-unit rate using the product's own
    /// conversion table (Rs.120 per carton of 12 → Rs.10 per packet).</summary>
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

    /// <summary>Returns what the next invoice number would be for a company on a
    /// given date, without consuming the serial. The entry screen shows this
    /// before the first save; the actual number is stamped by CreateAsync.
    /// The counter is self-healed from the invoices actually on file, so the
    /// preview can never fall behind an existing number.</summary>
    public async Task<NextPurchaseInvoiceNumberDto> GetNextNumberAsync(DateOnly invoiceDate, CancellationToken ct = default)
    {
        var fy = await FiscalYearResolver.ResolveAsync(_db, _currentUser.CompanyId, invoiceDate, ct);
        var counter = await ResolvePICounterAsync(fy, ct);
        var serial = counter.LastSerial + 1;
        return new NextPurchaseInvoiceNumberDto($"PI-{serial}-{fy.Label}", serial, fy.Label);
    }

    /// <summary>Finds (or creates on demand) the per-company, per-fiscal-year
    /// "PI" serial counter — and repairs it first whenever it has drifted
    /// behind the highest invoice serial actually on file. A counter that was
    /// deleted, reset or rolled back while older invoices remain would
    /// otherwise stamp duplicate numbers ("PI-1" twice); healing it against the
    /// invoices keeps the preview and the generator pointing at the same,
    /// never-reused serial. Healing stays inside the one fiscal year so the
    /// next year's first invoice still starts at "PI-1".</summary>
    private async Task<BillSerialCounter> ResolvePICounterAsync(FiscalYear fy, CancellationToken ct)
    {
        var companyId = _currentUser.CompanyId;
        var counter = await _db.BillSerialCounters
            .SingleOrDefaultAsync(c => c.CompanyId == companyId && c.Key == "PI" && c.FiscalYearId == fy.Id && !c.IsDeleted, ct);
        if (counter is null)
        {
            counter = new BillSerialCounter { CompanyId = companyId, Key = "PI", FiscalYearId = fy.Id, LastSerial = 0 };
            _db.BillSerialCounters.Add(counter);
            await _db.SaveChangesAsync(ct);
        }

        var existingSerials = await _db.PurchaseInvoices
            .Where(i => i.CompanyId == companyId && !i.IsDeleted && i.InvoiceNumber.StartsWith("PI-")
                && (i.FiscalYearId == fy.Id
                    || (i.FiscalYearId == null && i.InvoiceDate >= fy.StartDate && i.InvoiceDate <= fy.EndDate)))
            .Select(i => i.InvoiceNumber)
            .ToListAsync(ct);
        var highest = existingSerials
            .Select(n => n.Split('-'))
            .Where(p => p.Length >= 2 && int.TryParse(p[1], out _))
            .Select(p => int.Parse(p[1]))
            .DefaultIfEmpty(0)
            .Max();
        if (counter.LastSerial < highest)
        {
            counter.LastSerial = highest;
            await _db.SaveChangesAsync(ct);
        }

        return counter;
    }

    /// <summary>Advances the per-company, per-fiscal-year "PI" purchase serial
    /// counter and returns the next invoice number ("PI-3-83/84"). The number
    /// is stamped when the draft is created so a saved invoice always carries
    /// its final number (a cancelled draft consumes the serial — the numbers
    /// run without gaps, as the tax office expects).</summary>
    private async Task<string> GenerateNumberAsync(FiscalYear fy, CancellationToken ct)
    {
        var counter = await ResolvePICounterAsync(fy, ct);

        counter.LastSerial += 1;
        await _db.SaveChangesAsync(ct);

        return $"PI-{counter.LastSerial}-{fy.Label}";
    }

    /// <summary>Normalizes the B.S. date to the stored "yyyy/MM/dd" form. The
    /// stamp on a new invoice is always supplied by the entry screen; a null
    /// value is tolerated so legacy callers keep working.</summary>
    private static string? ValidateBsDate(string? invoiceDateBs)
    {
        if (string.IsNullOrWhiteSpace(invoiceDateBs))
            return null;
        var trimmed = invoiceDateBs.Trim();
        if (!System.Text.RegularExpressions.Regex.IsMatch(trimmed, @"^\d{4}/\d{2}/\d{2}$"))
            throw new AppException("Invoice date (Nepali) must be in yyyy/MM/dd format.");
        return trimmed;
    }

    private static void EnsureEditable(PurchaseInvoice invoice)
    {
        if (invoice.Status == DocumentStatus.Cancelled)
            throw new AppException($"Invoice {invoice.InvoiceNumber} is Cancelled and cannot be edited.");
    }

    private async Task<PurchaseInvoice> GetOwnedAsync(Guid id, CancellationToken ct)
    {
        var invoice = await _db.PurchaseInvoices
            .Include(i => i.Supplier)
            .Include(i => i.LedgerAccount)
            .Include(i => i.SubLedger)
            .Include(i => i.Lines).ThenInclude(l => l.Product).ThenInclude(p => p!.UnitConversions)
            .Include(i => i.Lines).ThenInclude(l => l.Account)
            .Include(i => i.Lines).ThenInclude(l => l.Unit)
            .SingleOrDefaultAsync(i => i.Id == id && i.CompanyId == _currentUser.CompanyId && !i.IsDeleted, ct);
        return invoice ?? throw new AppException("Purchase invoice not found.");
    }

    private static PurchaseInvoiceDto ToDto(PurchaseInvoice i) => new(
        i.Id, i.InvoiceNumber, i.SupplierId, i.Supplier.Name, i.SupplierReferenceNo,
        i.InvoiceDate, i.InvoiceDateBs, i.PaymentTerms, i.BillType, i.Mode.ToString(), i.DiscountType, i.DiscountValue, i.Status.ToString(),
        i.SubTotalAmount, i.DiscountAmount, i.VatAmount, i.RoundOffAmount, i.GrandTotalAmount,
        i.AmountPaid, i.GrandTotalAmount - i.AmountPaid, i.Narration,
        i.ChequeBankName, i.ChequeNumber, i.ChequeDate,
        i.LedgerAccountId, i.LedgerAccount?.Name, i.SubLedgerId, i.SubLedger?.Name,
        i.Lines.Select(l => new PurchaseInvoiceLineDto(
            l.Id, l.ProductId, l.Product?.Name, l.AccountId, l.Account?.Name, l.Description, l.UnitId, l.Unit.Name,
            l.Quantity, l.Rate, l.DiscountPercent, l.DiscountType, l.DiscountValue, l.VatPercent, l.LineAmount)).ToList());
}
