using MasterPOS.Application.Common;
using MasterPOS.Domain.Accounting;
using MasterPOS.Domain.Common;
using MasterPOS.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace MasterPOS.Application.Accounting;

/// <summary>Contra vouchers (Tally F6): money moving between two of the
/// company's own asset ledgers — Cash to Bank, Bank to eSewa, Cheques in
/// Hand to Bank — with no income or expense touched anywhere.
///
/// Deliberately thin: the validation is what makes it a contra rather than a
/// mis-filed expense (both sides must be leaf ledgers of type Asset), and the
/// posting reuses the shared journal writer so a contra is a first-class
/// <see cref="JournalEntry"/> in the register, the Day Book and the Trial
/// Balance like every other voucher.</summary>
public class ContraVoucherService : IContraVoucherService
{
    private readonly MasterPosDbContext _db;
    private readonly ICurrentUserContext _currentUser;
    private readonly IAuditLogger _auditLogger;

    public ContraVoucherService(MasterPosDbContext db, ICurrentUserContext currentUser, IAuditLogger auditLogger)
    {
        _db = db;
        _currentUser = currentUser;
        _auditLogger = auditLogger;
    }

    public async Task<ContraDto> CreateAsync(CreateContraRequest request, CancellationToken ct = default)
    {
        if (request.Amount <= 0m)
            throw new AppException("Enter a positive amount.");
        if (request.FromAccountId == request.ToAccountId)
            throw new AppException("Pick two different ledgers — a contra moves money from one to the other.");

        var ids = new[] { request.FromAccountId, request.ToAccountId };
        var accounts = await _db.ChartOfAccounts
            .Where(a => a.CompanyId == _currentUser.CompanyId && !a.IsDeleted && ids.Contains(a.Id))
            .ToListAsync(ct);

        var from = accounts.FirstOrDefault(a => a.Id == request.FromAccountId)
            ?? throw new AppException("The paying ledger does not exist.");
        var to = accounts.FirstOrDefault(a => a.Id == request.ToAccountId)
            ?? throw new AppException("The receiving ledger does not exist.");

        foreach (var account in new[] { from, to })
        {
            if (account.IsGroup)
                throw new AppException($"'{account.Name}' is a group — pick a ledger inside it.");
            if (account.AccountType != AccountType.Asset)
                throw new AppException(
                    $"'{account.Name}' is not an Asset ledger. A contra moves money between the company's own " +
                    "accounts (Cash, Bank and their sub-ledgers), so it can never touch income or expense.");
        }

        var amount = Math.Round(request.Amount, 2);
        var branchId = _currentUser.BranchId
            ?? throw new AppException("Your account has no default branch assigned.");
        var journalNumber = await AutopostJournalWriter.GenerateJournalNumberAsync(_db, _currentUser.CompanyId, ct);

        var title = string.IsNullOrWhiteSpace(request.Narration)
            ? $"Contra: {from.Name} → {to.Name}"
            : $"Contra: {from.Name} → {to.Name} — {request.Narration.Trim()}";

        var entry = AutopostJournalWriter.BuildEntry(
            _currentUser.CompanyId, branchId, journalNumber, title,
            new (Guid AccountId, decimal Debit, decimal Credit, string? Narration)[]
            {
                (to.Id, amount, 0m, $"Received into {to.Name}"),
                (from.Id, 0m, amount, $"Paid out of {from.Name}"),
            },
            VoucherTypes.Contra, null);
        // The operator picks the date, so a transfer made today can be booked
        // on the day it actually happened.
        entry.EntryDate = request.Date;

        _db.JournalEntries.Add(entry);
        await _db.SaveChangesAsync(ct);
        await _auditLogger.LogAsync("Posted", "Accounting.JournalEntries", entry.Id,
            $"posted contra {journalNumber} Rs. {amount:0.00} ({from.Name} → {to.Name})", ct);

        return new ContraDto(entry.Id, journalNumber, request.Date,
            from.Id, from.Name, to.Id, to.Name, amount, request.Narration);
    }

    public async Task<IReadOnlyList<ContraDto>> ListAsync(int take = 50, CancellationToken ct = default)
    {
        var entries = await _db.JournalEntries
            .AsNoTracking()
            .Include(e => e.Lines).ThenInclude(l => l.Account)
            .Where(e => e.CompanyId == _currentUser.CompanyId
                && e.Status == DocumentStatus.Posted
                && e.VoucherType == VoucherTypes.Contra)
            .ForActiveBranch(_currentUser.BranchId)
            .OrderByDescending(e => e.EntryDate)
            // CreatedAtUtc, NOT JournalNumber: JE numbers are strings and go
            // JE-999 → JE-1000, at which point a STRING descending sort puts
            // every new voucher BELOW the old ones and Take() drops it (the
            // recent list stopped showing new contras once the counter hit
            // four digits, 12/13/2026).
            .ThenByDescending(e => e.CreatedAtUtc)
            .Take(Math.Clamp(take, 1, 500))
            .ToListAsync(ct);

        return entries.Select(e =>
        {
            var debit = e.Lines.FirstOrDefault(l => l.DebitAmount > 0m);
            var credit = e.Lines.FirstOrDefault(l => l.CreditAmount > 0m);
            return new ContraDto(e.Id, e.JournalNumber, e.EntryDate,
                credit?.AccountId ?? Guid.Empty, credit?.Account?.Name ?? "—",
                debit?.AccountId ?? Guid.Empty, debit?.Account?.Name ?? "—",
                Math.Round(debit?.DebitAmount ?? 0m, 2),
                e.Narration);
        }).ToList();
    }
}
