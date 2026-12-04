using MasterPOS.Application.Common;
using MasterPOS.Domain.Accounting;
using MasterPOS.Domain.Common;
using MasterPOS.Domain.Sales;
using MasterPOS.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace MasterPOS.Application.Accounting;

/// <summary>Implements the outstanding-cheque treasury behind IChequeDepositService.</summary>
public class ChequeDepositService : IChequeDepositService
{
    private readonly MasterPosDbContext _db;
    private readonly ICurrentUserContext _currentUser;
    private readonly IAuditLogger _auditLogger;

    public ChequeDepositService(MasterPosDbContext db, ICurrentUserContext currentUser, IAuditLogger auditLogger)
    {
        _db = db;
        _currentUser = currentUser;
        _auditLogger = auditLogger;
    }

    private const string SourceOrder = "Order";
    private const string SourceParty = "Party";
    private const string SourceReceived = "Received";

    public async Task<IReadOnlyList<OutstandingChequeDto>> ListOutstandingAsync(CancellationToken ct = default)
        => await ListAsync(deposited: false, cleared: false, ct);

    public async Task<IReadOnlyList<OutstandingChequeDto>> ListDepositedAsync(CancellationToken ct = default)
        => await ListAsync(deposited: true, cleared: false, ct);

    public async Task<IReadOnlyList<OutstandingChequeDto>> ListClearedAsync(CancellationToken ct = default)
        => await ListAsync(deposited: false, cleared: true, ct);

    private async Task<IReadOnlyList<OutstandingChequeDto>> ListAsync(bool deposited, bool cleared, CancellationToken ct)
    {
        var companyId = _currentUser.CompanyId;

        var orders = await _db.OrderPayments
            .Where(p => p.Order.CompanyId == companyId && !p.Order.IsDeleted && !p.IsDeleted
                && (p.PaymentMode == PaymentMode.Cheque || p.PaymentMode == PaymentMode.Pdc))
            .Select(p => new OutstandingChequeDto(
                p.Id, SourceOrder, SourceReceived,
                p.ChequeBankName!, p.ChequeNumber!,
                p.ChequeDate, p.Amount,
                p.Order.OrderNumber,
                DateOnly.FromDateTime(p.PaidAtUtc),
                p.ChequeDate))
            .ToListAsync(ct);

        var parties = await _db.PartyPayments
            .Where(p => p.CompanyId == companyId && !p.IsDeleted
                && (p.PaymentMode == PaymentMode.Cheque || p.PaymentMode == PaymentMode.Pdc))
            .Select(p => new OutstandingChequeDto(
                p.Id, SourceParty, p.Direction.ToString(),
                p.ChequeBankName!, p.ChequeNumber!,
                p.ChequeDate, p.Amount,
                p.Party.Name,
                p.PaymentDate,
                p.ChequeDate))
            .ToListAsync(ct);

        var all = orders.Concat(parties).ToList();

        // Received cheques clear through the DepositedAtUtc stamp, issued ones
        // through ClearedAtUtc — neither is on the DTO, so filter after
        // building, using the per-source state columns.
        var orderDeposited = await _db.OrderPayments
            .Where(p => p.DepositedAtUtc != null && (p.PaymentMode == PaymentMode.Cheque || p.PaymentMode == PaymentMode.Pdc)
                && p.Order.CompanyId == companyId)
            .Select(p => p.Id).ToListAsync(ct);
        var partyDeposited = await _db.PartyPayments
            .Where(p => p.DepositedAtUtc != null && (p.PaymentMode == PaymentMode.Cheque || p.PaymentMode == PaymentMode.Pdc)
                && p.CompanyId == companyId)
            .Select(p => p.Id).ToListAsync(ct);
        var orderCleared = new List<Guid>();
        var partyCleared = await _db.PartyPayments
            .Where(p => p.ClearedAtUtc != null && (p.PaymentMode == PaymentMode.Cheque || p.PaymentMode == PaymentMode.Pdc)
                && p.CompanyId == companyId)
            .Select(p => p.Id).ToListAsync(ct);

        if (deposited)
        {
            return all.Where(c =>
                (c.Source == SourceOrder && orderDeposited.Contains(c.ChequeId))
                || (c.Source == SourceParty && partyDeposited.Contains(c.ChequeId))).ToList();
        }

        if (cleared)
        {
            return all.Where(c =>
                (c.Source == SourceOrder && orderCleared.Contains(c.ChequeId))
                || (c.Source == SourceParty && partyCleared.Contains(c.ChequeId))).ToList();
        }

        var outstandingOrderIds = await _db.OrderPayments
            .Where(p => p.DepositedAtUtc == null && (p.PaymentMode == PaymentMode.Cheque || p.PaymentMode == PaymentMode.Pdc)
                && p.Order.CompanyId == companyId)
            .Select(p => p.Id).ToListAsync(ct);
        var outstandingPartyIds = await _db.PartyPayments
            .Where(p => p.DepositedAtUtc == null && p.ClearedAtUtc == null
                && (p.PaymentMode == PaymentMode.Cheque || p.PaymentMode == PaymentMode.Pdc)
                && p.CompanyId == companyId)
            .Select(p => p.Id).ToListAsync(ct);
        return all.Where(c =>
            (c.Source == SourceOrder && outstandingOrderIds.Contains(c.ChequeId))
            || (c.Source == SourceParty && outstandingPartyIds.Contains(c.ChequeId))).ToList();
    }

    public async Task<OutstandingChequeDto> DepositAsync(Guid chequeId, string source, CancellationToken ct = default)
    {
        var companyId = _currentUser.CompanyId;
        var branchId = _currentUser.BranchId
            ?? throw new AppException("Your account has no default branch assigned.");

        OutstandingChequeDto cheque;
        if (source == SourceOrder)
        {
            var payment = await _db.OrderPayments
                .Include(p => p.Order)
                .SingleOrDefaultAsync(p => p.Id == chequeId && p.Order.CompanyId == companyId && !p.IsDeleted, ct)
                ?? throw new AppException("The cheque payment was not found.");
            if (payment.DepositedAtUtc is not null)
                throw new AppException("This cheque is already deposited.");
            if (!ChequePayment.IsCheque(payment.PaymentMode))
                throw new AppException("The selected payment is not a cheque.");

            payment.DepositedAtUtc = DateTime.UtcNow;
            cheque = new OutstandingChequeDto(
                payment.Id, SourceOrder, SourceReceived, payment.ChequeBankName!, payment.ChequeNumber!,
                payment.ChequeDate, payment.Amount, payment.Order.OrderNumber,
                DateOnly.FromDateTime(payment.PaidAtUtc), payment.ChequeDate);
            await PostDepositJournalAsync(companyId, branchId, payment.Amount,
                $"Order {payment.Order.OrderNumber} — {payment.ChequeBankName} cheque", ct);
            await _auditLogger.LogAsync("Deposited", "Sales.OrderPayments", payment.Id,
                $"deposited {payment.ChequeBankName} cheque #{payment.ChequeNumber} (Rs. {payment.Amount:0.00}) for order {payment.Order.OrderNumber}", ct);
        }
        else if (source == SourceParty)
        {
            var payment = await _db.PartyPayments
                .Include(p => p.Party)
                .SingleOrDefaultAsync(p => p.Id == chequeId && p.CompanyId == companyId && !p.IsDeleted, ct)
                ?? throw new AppException("The cheque payment was not found.");
            if (payment.DepositedAtUtc is not null)
                throw new AppException("This cheque is already deposited.");
            if (payment.ClearedAtUtc is not null)
                throw new AppException("This is an issued cheque that has already been cleared.");
            if (payment.Direction == PartyPaymentDirection.Paid)
                throw new AppException("This is a cheque you issued — clear it when the bank pays out, don't deposit it.");
            if (!ChequePayment.IsCheque(payment.PaymentMode))
                throw new AppException("The selected payment is not a cheque.");

            payment.DepositedAtUtc = DateTime.UtcNow;
            cheque = new OutstandingChequeDto(
                payment.Id, SourceParty, payment.Direction.ToString(), payment.ChequeBankName!, payment.ChequeNumber!,
                payment.ChequeDate, payment.Amount, payment.Party.Name,
                payment.PaymentDate, payment.ChequeDate);
            await PostDepositJournalAsync(companyId, branchId, payment.Amount,
                $"Party payment — {payment.Party.Name} — {payment.ChequeBankName} cheque", ct);
            await _auditLogger.LogAsync("Deposited", "Accounting.PartyPayments", payment.Id,
                $"deposited {payment.ChequeBankName} cheque #{payment.ChequeNumber} (Rs. {payment.Amount:0.00}) for '{payment.Party.Name}'", ct);
        }
        else
        {
            throw new AppException($"Unknown cheque source '{source}'.");
        }

        await _db.SaveChangesAsync(ct);
        return cheque;
    }

    /// <summary>Marks an issued (paid-out) cheque as honoured by the bank and
    /// posts Dr Cheques Issued / Cr Bank — the mirror of the recognition entry
    /// raised when the cheque was handed over.</summary>
    public async Task<OutstandingChequeDto> ClearAsync(Guid chequeId, string source, CancellationToken ct = default)
    {
        if (source != SourceParty)
            throw new AppException("Only party-payment cheques are tracked for clearing.");

        var companyId = _currentUser.CompanyId;
        var branchId = _currentUser.BranchId
            ?? throw new AppException("Your account has no default branch assigned.");

        var payment = await _db.PartyPayments
            .Include(p => p.Party)
            .SingleOrDefaultAsync(p => p.Id == chequeId && p.CompanyId == companyId && !p.IsDeleted, ct)
            ?? throw new AppException("The cheque payment was not found.");
        if (payment.Direction != PartyPaymentDirection.Paid)
            throw new AppException("Only issued (paid-out) cheques can be cleared.");
        if (payment.ClearedAtUtc is not null)
            throw new AppException("This cheque is already cleared.");
        if (payment.DepositedAtUtc is not null)
            throw new AppException("This cheque was deposited as received — use the deposit screen instead.");
        if (!ChequePayment.IsCheque(payment.PaymentMode))
            throw new AppException("The selected payment is not a cheque.");

        payment.ClearedAtUtc = DateTime.UtcNow;
        var cheque = new OutstandingChequeDto(
            payment.Id, SourceParty, payment.Direction.ToString(), payment.ChequeBankName!, payment.ChequeNumber!,
            payment.ChequeDate, payment.Amount, payment.Party.Name,
            payment.PaymentDate, payment.ChequeDate);
        await PostClearJournalAsync(companyId, branchId, payment.Amount,
            $"Party payment — {payment.Party.Name} — {payment.ChequeBankName} cheque issued", ct);
        await _auditLogger.LogAsync("Cleared", "Accounting.PartyPayments", payment.Id,
            $"cleared {payment.ChequeBankName} cheque #{payment.ChequeNumber} (Rs. {payment.Amount:0.00}) issued for '{payment.Party.Name}'", ct);

        await _db.SaveChangesAsync(ct);
        return cheque;
    }

    private async Task PostDepositJournalAsync(Guid companyId, Guid branchId, decimal amount, string narration, CancellationToken ct)
    {
        var bankAccount = await AutopostJournalWriter.GetAccountAsync(_db, companyId, "Bank", AccountType.Asset, ct);
        var chequesInHand = await AutopostJournalWriter.GetAccountAsync(_db, companyId, "Cheques in Hand", AccountType.Asset, ct);

        var journalNumber = await AutopostJournalWriter.GenerateJournalNumberAsync(_db, companyId, ct);
        var entry = AutopostJournalWriter.BuildEntry(companyId, branchId, journalNumber, narration, new (Guid, decimal, decimal, string?)[]
        {
            (bankAccount.Id, amount, 0m, "Cheque deposited to bank"),
            (chequesInHand.Id, 0m, amount, "Cheque cleared from hand"),
        }, VoucherTypes.Cheque, null);
        _db.JournalEntries.Add(entry);
        await _auditLogger.LogAsync("Posted", "Accounting.JournalEntries", entry.Id,
            $"auto-posted cheque deposit {journalNumber} (Rs. {amount:0.00})", ct);
    }

    private async Task PostClearJournalAsync(Guid companyId, Guid branchId, decimal amount, string narration, CancellationToken ct)
    {
        var bankAccount = await AutopostJournalWriter.GetAccountAsync(_db, companyId, "Bank", AccountType.Asset, ct);
        var chequesIssued = await AutopostJournalWriter.GetAccountAsync(_db, companyId, "Cheques Issued", AccountType.Liability, ct);

        var journalNumber = await AutopostJournalWriter.GenerateJournalNumberAsync(_db, companyId, ct);
        var entry = AutopostJournalWriter.BuildEntry(companyId, branchId, journalNumber, narration, new (Guid, decimal, decimal, string?)[]
        {
            (chequesIssued.Id, amount, 0m, "Issued cheque honoured by the bank"),
            (bankAccount.Id, 0m, amount, "Bank pays the issued cheque"),
        }, VoucherTypes.Cheque, null);
        _db.JournalEntries.Add(entry);
        await _auditLogger.LogAsync("Posted", "Accounting.JournalEntries", entry.Id,
            $"auto-posted issued-cheque clearing {journalNumber} (Rs. {amount:0.00})", ct);
    }
}