using MasterPOS.Application.Common;
using MasterPOS.Domain.Accounting;
using MasterPOS.Domain.Common;
using MasterPOS.Domain.Masters;
using MasterPOS.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace MasterPOS.Application.Accounting;

public class PartyPaymentService : IPartyPaymentService
{
    private readonly MasterPosDbContext _db;
    private readonly ICurrentUserContext _currentUser;
    private readonly IAuditLogger _auditLogger;

    public PartyPaymentService(MasterPosDbContext db, ICurrentUserContext currentUser, IAuditLogger auditLogger)
    {
        _db = db;
        _currentUser = currentUser;
        _auditLogger = auditLogger;
    }

    public async Task<PartyPaymentDto> CreateAsync(CreatePartyPaymentRequest request, CancellationToken ct = default)
    {
        var branchId = _currentUser.BranchId
            ?? throw new AppException("Your account has no default branch assigned.");

        if (request.Amount <= 0)
            throw new AppException("Amount must be greater than zero.");
        if (!Enum.TryParse<PartyPaymentDirection>(request.Direction, ignoreCase: true, out var direction))
            throw new AppException($"Unknown direction '{request.Direction}'.");
        if (!Enum.TryParse<PaymentMode>(request.PaymentMode, ignoreCase: true, out var mode))
            throw new AppException($"Unknown payment mode '{request.PaymentMode}'.");

        // A payment/receipt voucher settles a party's balance, so it offers the
        // same money-movement modes as a purchase payment. The billing-only
        // pseudo-modes (Staff Credit, Credit) must never reach
        // Accounting.PartyPayments — its CHECK constraint rejects them and the
        // raw SqlException that follows is useless to the operator.
        if (mode is not (PaymentMode.Cash or PaymentMode.Cheque or PaymentMode.Pdc or PaymentMode.BankTransfer))
            throw new AppException($"'{request.PaymentMode}' is not a valid payment mode. Use Cash, Cheque, PDC or Bank.");

        var (bankName, chequeNumber, chequeDate) = ChequePayment.Validate(
            mode, request.ChequeBankName, request.ChequeNumber, request.ChequeDate);
        if (mode == PaymentMode.Pdc && chequeDate is not null && chequeDate <= request.PaymentDate)
            throw new AppException("A post-dated cheque's cheque date must be after the payment date.");
        if (mode == PaymentMode.Cheque && chequeDate is not null && chequeDate > request.PaymentDate)
            throw new AppException("A presented cheque's date cannot be after the payment date — use the Pdc mode instead.");

        var party = await _db.Parties.SingleOrDefaultAsync(
            p => p.Id == request.PartyId && p.CompanyId == _currentUser.CompanyId && !p.IsDeleted, ct)
            ?? throw new AppException("The selected party does not exist.");

        PartyPaymentReferenceType? referenceType = null;
        if (!string.IsNullOrWhiteSpace(request.ReferenceType))
        {
            if (!Enum.TryParse<PartyPaymentReferenceType>(request.ReferenceType, ignoreCase: true, out var parsed))
                throw new AppException($"Unknown reference type '{request.ReferenceType}'.");
            if (request.ReferenceId is not { } referenceId)
                throw new AppException("A reference type was given without a reference id.");
            referenceType = parsed;
            await ApplyReferenceSideEffectAsync(parsed, referenceId, party.Id, request.Amount, ct);
        }

        var payment = new PartyPayment
        {
            CompanyId = _currentUser.CompanyId,
            BranchId = branchId,
            PartyId = party.Id,
            Direction = direction,
            Amount = request.Amount,
            PaymentMode = mode,
            VoucherNumber = await AutopostJournalWriter.GeneratePartyPaymentVoucherNumberAsync(_db, _currentUser.CompanyId, direction, ct),
            ReferenceType = referenceType,
            ReferenceId = referenceType is null ? null : request.ReferenceId,
            PaymentDate = request.PaymentDate,
            Narration = request.Narration,
            ChequeBankName = bankName,
            ChequeNumber = chequeNumber,
            ChequeDate = chequeDate,
        };
        _db.PartyPayments.Add(payment);

        // Every payment entry also moves the books, same as a settle-on-
        // invoice: cash stays in the Cash account, a cheque or post-dated
        // cheque received in parks in "Cheques in Hand" until it is deposited
        // to the bank (a separate, manual step — mirroring the POS). An issued
        // (paid-out) cheque, by contrast, stays in the "Cheques Issued"
        // liability until the vendor presents it — only then does the bank
        // account fall — while every other outgoing mode (bank transfer, card,
        // wallet) and cash leaves the Bank/Cash account immediately.
        // Dr Sundry Creditors / Cr Cash·Bank·Cheques Issued when money goes out
        // (Paid), the mirror when money comes in (Received). The party ledger
        // and the cash/bank books then always agree.
        var payableAccount = await AutopostJournalWriter.GetAccountAsync(_db, _currentUser.CompanyId, "Sundry Creditors", AccountType.Liability, ct);
        var receivableAccount = await AutopostJournalWriter.GetAccountAsync(_db, _currentUser.CompanyId, "Sundry Debtors", AccountType.Asset, ct);
        var cashAccount = await AutopostJournalWriter.GetAccountAsync(_db, _currentUser.CompanyId, "Cash", AccountType.Asset, ct);
        var bankAccount = await AutopostJournalWriter.GetAccountAsync(_db, _currentUser.CompanyId, "Bank", AccountType.Asset, ct);
        var chequesInHandAccount = await AutopostJournalWriter.GetAccountAsync(_db, _currentUser.CompanyId, "Cheques in Hand", AccountType.Asset, ct);
        var chequesIssuedAccount = await AutopostJournalWriter.GetAccountAsync(_db, _currentUser.CompanyId, "Cheques Issued", AccountType.Liability, ct);

        // A "Bank" payment may name the exact bank ledger the money moved
        // through; every other mode falls back to the per-mode account pin
        // (Settings → Payment Modes) and then the heuristic — Cash → Cash,
        // a cheque → Cheques Issued/In Hand, the rest → Bank.
        ChartOfAccount outAccount;
        if (mode == PaymentMode.BankTransfer && request.BankAccountId is { } bankAccountId)
        {
            var pickedBank = await _db.ChartOfAccounts.AsNoTracking()
                .FirstOrDefaultAsync(a => a.Id == bankAccountId && a.CompanyId == _currentUser.CompanyId, ct)
                ?? throw new AppException("The selected bank account was not found.");
            if (pickedBank.IsGroup || pickedBank.AccountType != AccountType.Asset)
                throw new AppException("Choose a bank ledger account (a leaf Asset account).");
            outAccount = pickedBank;
        }
        else
        {
            var fallback = mode == PaymentMode.Cash ? cashAccount
                : ChequePayment.IsCheque(mode)
                    ? direction == PartyPaymentDirection.Paid ? chequesIssuedAccount : chequesInHandAccount
                : bankAccount;
            outAccount = await PaymentModeLedgerService.GetAccountAsync(
                _db, _currentUser.CompanyId, mode.ToString(), fallback, ct);
        }
        var narration = string.IsNullOrWhiteSpace(request.Narration) ? $"{direction} payment" : request.Narration;

        var journalNumber = await AutopostJournalWriter.GenerateJournalNumberAsync(_db, _currentUser.CompanyId, ct);
        var entry = AutopostJournalWriter.BuildEntry(
            _currentUser.CompanyId, branchId, journalNumber, $"{narration} — {mode}",
            direction == PartyPaymentDirection.Paid
                ? new List<(Guid AccountId, decimal Debit, decimal Credit, string? Narration)>
                {
                    (payableAccount.Id, request.Amount, 0m, $"{direction} — {party.Name}"),
                    (outAccount.Id, 0m, request.Amount, $"{mode} {direction.ToString().ToLowerInvariant()}"),
                }
                : new List<(Guid AccountId, decimal Debit, decimal Credit, string? Narration)>
                {
                    (outAccount.Id, request.Amount, 0m, $"{mode} {direction.ToString().ToLowerInvariant()}"),
                    (receivableAccount.Id, 0m, request.Amount, $"{direction} — {party.Name}"),
                },
            direction == PartyPaymentDirection.Received ? VoucherTypes.Receipt : VoucherTypes.Payment,
            payment.VoucherNumber);
        _db.JournalEntries.Add(entry);

        await _db.SaveChangesAsync(ct);
        await _auditLogger.LogAsync("Created", "Accounting.PartyPayments", payment.Id,
            $"recorded {direction} payment of Rs. {payment.Amount:0.00} for '{party.Name}'", ct);
        await _auditLogger.LogAsync("Posted", "Accounting.JournalEntries", entry.Id,
            $"auto-posted payment journal {journalNumber} (Rs. {request.Amount:0.00})", ct);
        return ToDto(await GetOwnedAsync(payment.Id, ct));
    }

    public async Task<PartyPaymentDto> GetAsync(Guid id, CancellationToken ct = default)
        => ToDto(await GetOwnedAsync(id, ct));

    public async Task<IReadOnlyList<PartyPaymentDto>> ListAsync(Guid? partyId = null, CancellationToken ct = default)
    {
        var query = _db.PartyPayments
            .Include(p => p.Party)
            .Where(p => p.CompanyId == _currentUser.CompanyId && !p.IsDeleted)
            .ForActiveBranch(_currentUser.BranchId, p => p.BranchId);
        if (partyId is { } id) query = query.Where(p => p.PartyId == id);

        var payments = await query.OrderByDescending(p => p.PaymentDate).ToListAsync(ct);
        return payments.Select(ToDto).ToList();
    }

    /// <summary>Read-only peek of the PV-/RV- number CreateAsync will claim
    /// for the given direction ('Paid' | 'Received') — nothing is reserved,
    /// so the entry form can display it before the voucher exists.</summary>
    public async Task<NextPartyPaymentVoucherNumberDto> GetNextNumberAsync(string direction, CancellationToken ct = default)
    {
        if (!Enum.TryParse<PartyPaymentDirection>(direction, ignoreCase: true, out var parsed))
            throw new AppException($"Unknown direction '{direction}'. Use Paid or Received.");
        return new NextPartyPaymentVoucherNumberDto(
            await AutopostJournalWriter.GeneratePartyPaymentVoucherNumberAsync(_db, _currentUser.CompanyId, parsed, ct));
    }

    public async Task<PartyPaymentDto> VoidAsync(Guid id, CancellationToken ct = default)
    {
        var payment = await GetOwnedAsync(id, ct);
        if (payment.ReversedByPaymentId is not null)
            throw new AppException("This payment/receipt has already been reversed.");
        if (payment.DepositedAtUtc is not null)
            throw new AppException("This cheque has already been deposited to the bank — reverse the deposit before editing the voucher.");
        if (payment.ClearedAtUtc is not null)
            throw new AppException("This issued cheque has already been cleared by the bank — record the reversal as a journal entry instead.");

        // Un-advance any invoice the payment had applied toward so the
        // invoice balance returns to its pre-payment state.
        if (payment.ReferenceType == PartyPaymentReferenceType.PurchaseInvoice && payment.ReferenceId is { } invoiceId)
        {
            var invoice = await _db.PurchaseInvoices.SingleOrDefaultAsync(
                i => i.Id == invoiceId && i.CompanyId == _currentUser.CompanyId && !i.IsDeleted, ct)
                ?? throw new AppException("The referenced purchase invoice does not exist.");
            invoice.AmountPaid = Math.Max(0m, invoice.AmountPaid - payment.Amount);
        }

        var branchId = _currentUser.BranchId
            ?? throw new AppException("Your account has no default branch assigned.");
        var reversedDirection = payment.Direction == PartyPaymentDirection.Paid
            ? PartyPaymentDirection.Received
            : PartyPaymentDirection.Paid;
        var label = $"{payment.PaymentMode} {payment.Direction.ToString().ToLowerInvariant()} for {payment.Party.Name}";

        // The reversal stays in the register as an opposite-direction entry so
        // the party ledger (which reads these rows directly) nets back to
        // zero while both vouchers remain visible for audit.
        var reversal = new PartyPayment
        {
            CompanyId = payment.CompanyId,
            BranchId = branchId,
            PartyId = payment.PartyId,
            Direction = reversedDirection,
            Amount = payment.Amount,
            PaymentMode = payment.PaymentMode,
            VoucherNumber = await AutopostJournalWriter.GeneratePartyPaymentVoucherNumberAsync(_db, _currentUser.CompanyId, reversedDirection, ct),
            ReferenceType = null,
            ReferenceId = null,
            PaymentDate = payment.PaymentDate,
            Narration = $"Reversal of {label}",
            ChequeBankName = payment.ChequeBankName,
            ChequeNumber = payment.ChequeNumber,
            ChequeDate = payment.ChequeDate,
        };
        _db.PartyPayments.Add(reversal);

        // Mirror journal against the original postings: the reversal of a Paid
        // entry brings the money back (Dr Cash/Bank/Cheques Issued,
        // Cr Sundry Creditors) and the reversal of a Received entry sends it
        // back (Dr Sundry Debtors, Cr Cash/Bank/Cheques in Hand) — the true
        // mirror of each draft, not the generic Received template which would
        // touch Sundry Debtors in both cases.
        var payableAccount = await AutopostJournalWriter.GetAccountAsync(_db, _currentUser.CompanyId, "Sundry Creditors", AccountType.Liability, ct);
        var receivableAccount = await AutopostJournalWriter.GetAccountAsync(_db, _currentUser.CompanyId, "Sundry Debtors", AccountType.Asset, ct);
        var cashAccount = await AutopostJournalWriter.GetAccountAsync(_db, _currentUser.CompanyId, "Cash", AccountType.Asset, ct);
        var bankAccount = await AutopostJournalWriter.GetAccountAsync(_db, _currentUser.CompanyId, "Bank", AccountType.Asset, ct);
        var chequesInHandAccount = await AutopostJournalWriter.GetAccountAsync(_db, _currentUser.CompanyId, "Cheques in Hand", AccountType.Asset, ct);
        var chequesIssuedAccount = await AutopostJournalWriter.GetAccountAsync(_db, _currentUser.CompanyId, "Cheques Issued", AccountType.Liability, ct);
        var outAccount = payment.PaymentMode == PaymentMode.Cash ? cashAccount
            : ChequePayment.IsCheque(payment.PaymentMode)
                ? payment.Direction == PartyPaymentDirection.Paid ? chequesIssuedAccount : chequesInHandAccount
            : bankAccount;
        outAccount = await PaymentModeLedgerService.GetAccountAsync(
            _db, _currentUser.CompanyId, payment.PaymentMode.ToString(), outAccount, ct);

        var journalNumber = await AutopostJournalWriter.GenerateJournalNumberAsync(_db, _currentUser.CompanyId, ct);
        var entry = AutopostJournalWriter.BuildEntry(
            _currentUser.CompanyId, branchId, journalNumber, $"Reversal of {label}",
            payment.Direction == PartyPaymentDirection.Paid
                ? new List<(Guid AccountId, decimal Debit, decimal Credit, string? Narration)>
                {
                    (outAccount.Id, payment.Amount, 0m, $"{payment.PaymentMode} refund — {payment.Party.Name}"),
                    (payableAccount.Id, 0m, payment.Amount, $"reverse {label}"),
                }
                : new List<(Guid AccountId, decimal Debit, decimal Credit, string? Narration)>
                {
                    (receivableAccount.Id, payment.Amount, 0m, $"reverse {label}"),
                    (outAccount.Id, 0m, payment.Amount, $"{payment.PaymentMode} paid back — {payment.Party.Name}"),
                },
            VoucherTypes.Reversal, reversal.VoucherNumber);
        _db.JournalEntries.Add(entry);

        await _db.SaveChangesAsync(ct);
        payment.ReversedByPaymentId = reversal.Id;
        await _db.SaveChangesAsync(ct);

        await _auditLogger.LogAsync("Voided", "Accounting.PartyPayments", payment.Id,
            $"reversed {payment.Direction} payment of Rs. {payment.Amount:0.00} for '{payment.Party.Name}'", ct);
        await _auditLogger.LogAsync("Posted", "Accounting.JournalEntries", entry.Id,
            $"auto-posted reversal journal {journalNumber} (Rs. {payment.Amount:0.00})", ct);
        return ToDto(await GetOwnedAsync(id, ct));
    }

    /// <summary>A PurchaseInvoice reference advances that invoice's own
    /// AmountPaid so the two views of "how much has been paid" never drift
    /// apart — same balance cap PurchaseInvoiceService.RecordPaymentAsync
    /// itself enforces. A PurchaseReturn/OpeningBalance reference is just a
    /// label for reporting; those documents don't track their own payment
    /// state.</summary>
    private async Task ApplyReferenceSideEffectAsync(
        PartyPaymentReferenceType referenceType, Guid referenceId, Guid partyId, decimal amount, CancellationToken ct)
    {
        if (referenceType != PartyPaymentReferenceType.PurchaseInvoice) return;

        var invoice = await _db.PurchaseInvoices.SingleOrDefaultAsync(
            i => i.Id == referenceId && i.CompanyId == _currentUser.CompanyId && !i.IsDeleted, ct)
            ?? throw new AppException("The referenced purchase invoice does not exist.");
        if (invoice.SupplierId != partyId)
            throw new AppException("The referenced purchase invoice belongs to a different party.");
        if (invoice.Status != DocumentStatus.Posted)
            throw new AppException($"Invoice {invoice.InvoiceNumber} must be Posted before recording a payment against it.");

        var remaining = invoice.GrandTotalAmount - invoice.AmountPaid;
        if (amount > remaining)
            throw new AppException($"Payment of Rs. {amount:0.00} exceeds invoice {invoice.InvoiceNumber}'s remaining balance of Rs. {remaining:0.00}.");

        invoice.AmountPaid += amount;
    }

    private async Task<PartyPayment> GetOwnedAsync(Guid id, CancellationToken ct)
    {
        var payment = await _db.PartyPayments
            .Include(p => p.Party)
            .SingleOrDefaultAsync(p => p.Id == id && p.CompanyId == _currentUser.CompanyId && !p.IsDeleted, ct);
        return payment ?? throw new AppException("Party payment not found.");
    }

    private static PartyPaymentDto ToDto(PartyPayment p) => new(
        p.Id, p.PartyId, p.Party.Name, p.Direction.ToString(), p.Amount, p.PaymentMode.ToString(),
        p.VoucherNumber, p.ReferenceType?.ToString(), p.ReferenceId, p.PaymentDate, p.Narration,
        p.ChequeBankName, p.ChequeNumber, p.ChequeDate);
}
