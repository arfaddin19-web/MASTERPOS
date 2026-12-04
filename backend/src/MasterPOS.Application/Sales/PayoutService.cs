using MasterPOS.Application.Accounting;
using MasterPOS.Application.Common;
using MasterPOS.Application.Masters;
using MasterPOS.Domain.Accounting;
using MasterPOS.Domain.Common;
using MasterPOS.Domain.Sales;
using MasterPOS.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace MasterPOS.Application.Sales;

public interface IPayoutService
{
    Task<PayoutDto> CreateAsync(CreatePayoutRequest request, CancellationToken ct = default);
    Task<IReadOnlyList<PayoutDto>> ListAsync(DateOnly? fromDate, DateOnly? toDate, CancellationToken ct = default);
    Task<PayoutDto> VoidAsync(Guid id, CancellationToken ct = default);
}

/// <summary>Till payouts — money drawn out of the cash during the working day.
/// Every payout is posted to the GL in the same transaction (Debit the chosen
/// cash-out account, Credit Cash), so the payout register doubles as a cash
/// drawer audit: each row links to its journal, and voiding a payout posts the
/// mirror journal (Debit Cash, Credit the same account).</summary>
public class PayoutService : IPayoutService
{
    private readonly MasterPosDbContext _db;
    private readonly ICurrentUserContext _currentUser;
    private readonly IAuditLogger _auditLogger;
    private readonly IBusinessDayService _businessDays;
    private readonly IDeviceBindingService _devices;

    public PayoutService(MasterPosDbContext db, ICurrentUserContext currentUser, IAuditLogger auditLogger,
        IBusinessDayService businessDays, IDeviceBindingService devices)
    {
        _db = db;
        _currentUser = currentUser;
        _auditLogger = auditLogger;
        _businessDays = businessDays;
        _devices = devices;
    }

    public async Task<PayoutDto> CreateAsync(CreatePayoutRequest request, CancellationToken ct = default)
    {
        var companyId = _currentUser.CompanyId;
        // Device lock: a payout can only be drawn from the register this
        // device is registered to (no header / no binding → no-op).
        await _devices.EnforceAsync(request.TerminalName, ct);
        if (request.Amount <= 0)
            throw new AppException("Payout amount must be greater than zero.");
        if (string.IsNullOrWhiteSpace(request.Reason))
            throw new AppException("A reason is required for the payout.");
        var amount = Math.Round(request.Amount, 2);

        var branchId = _currentUser.BranchId
            ?? await _db.Branches
                .Where(b => b.CompanyId == companyId)
                .OrderBy(b => b.Name)
                .Select(b => (Guid?)b.Id)
                .FirstOrDefaultAsync(ct)
            ?? throw new AppException("No branch is assigned to perform a till payout.");
        await _businessDays.EnsureDateOpenAsync(companyId, branchId,
            DateOnly.FromDateTime(DateTime.UtcNow), "Till payouts", ct);

        Guid accountId;
        if (request.AccountId is { } requestedId)
        {
            var account = await _db.ChartOfAccounts
                .SingleOrDefaultAsync(a => a.Id == requestedId && a.CompanyId == companyId && !a.IsDeleted, ct)
                ?? throw new AppException("The selected cash-out account is not available.");
            if (account.IsGroup)
                throw new AppException($"'{account.Name}' is a group heading — pick a posting account.");
            accountId = account.Id;
        }
        else
        {
            accountId = (await AutopostJournalWriter.GetAccountAsync(_db, companyId, "Cash Out", AccountType.Expense, ct)).Id;
        }

        var cashAccount = await AutopostJournalWriter.GetAccountAsync(_db, companyId, "Cash", AccountType.Asset, ct);

        var reason = request.Reason.Trim();
        var payoutNumber = await ResolveNextPayoutNumberAsync(ct);
        var now = DateTime.UtcNow;
        var journalNumber = await AutopostJournalWriter.GenerateJournalNumberAsync(_db, companyId, ct);
        var entry = AutopostJournalWriter.BuildEntry(companyId, branchId, journalNumber,
            $"Cash payout {payoutNumber} — {reason}",
            new (Guid AccountId, decimal Debit, decimal Credit, string? Narration)[]
            {
                (accountId, amount, 0m, reason),
                (cashAccount.Id, 0m, amount, $"Cash payout {payoutNumber}"),
            }, VoucherTypes.Payout, payoutNumber);

        var payout = new CashPayout
        {
            CompanyId = companyId,
            BranchId = branchId,
            PayoutNumber = payoutNumber,
            PayoutDate = DateOnly.FromDateTime(now),
            PayoutDateUtc = now,
            Amount = amount,
            Reason = reason,
            ReceivedByName = string.IsNullOrWhiteSpace(request.ReceivedByName) ? null : request.ReceivedByName.Trim(),
            TerminalName = string.IsNullOrWhiteSpace(request.TerminalName) ? null : request.TerminalName.Trim(),
            CashierUserId = _currentUser.UserId,
            AccountId = accountId,
            JournalEntryId = entry.Id,
        };

        _db.JournalEntries.Add(entry);
        _db.CashPayouts.Add(payout);
        await _db.SaveChangesAsync(ct);

        await _auditLogger.LogAsync("Created", "Sales.CashPayouts", payout.Id,
            $"till payout {payoutNumber} of Rs. {amount:0.00} — {reason}", ct);
        await _auditLogger.LogAsync("Posted", "Accounting.JournalEntries", entry.Id,
            $"auto-posted payout journal {journalNumber} (Rs. {amount:0.00})", ct);

        return await ToDtoAsync(payout, ct);
    }

    public async Task<IReadOnlyList<PayoutDto>> ListAsync(DateOnly? fromDate, DateOnly? toDate, CancellationToken ct = default)
    {
        var query = _db.CashPayouts
            .Where(p => p.CompanyId == _currentUser.CompanyId && !p.IsDeleted)
            .ForActiveBranch(_currentUser.BranchId, p => p.BranchId);
        if (fromDate is { } f) query = query.Where(p => p.PayoutDate >= f);
        if (toDate is { } t) query = query.Where(p => p.PayoutDate <= t);

        var rows = await query.OrderByDescending(p => p.PayoutDateUtc).ToListAsync(ct);

        var userIds = rows.Select(p => p.CashierUserId).Where(u => u != null).Cast<Guid>().Distinct().ToList();
        var users = userIds.Count > 0
            ? await _db.Users.Where(u => userIds.Contains(u.Id)).ToDictionaryAsync(u => u.Id, u => u.FullName, ct)
            : new Dictionary<Guid, string>();

        var accountIds = rows.Select(p => p.AccountId).Distinct().ToList();
        var accounts = await _db.ChartOfAccounts
            .Where(a => accountIds.Contains(a.Id))
            .ToDictionaryAsync(a => a.Id, a => a.Name, ct);

        return rows.Select(p => new PayoutDto(
            p.Id, p.PayoutNumber, p.PayoutDate, p.PayoutDateUtc, p.Amount, p.Reason, p.ReceivedByName,
            p.CashierUserId is { } uid ? users.GetValueOrDefault(uid) : null, p.TerminalName,
            p.AccountId, accounts.GetValueOrDefault(p.AccountId) ?? "—",
            p.JournalEntryId, p.VoidedAtUtc)).ToList();
    }

    public async Task<PayoutDto> VoidAsync(Guid id, CancellationToken ct = default)
    {
        var payout = await GetOwnedAsync(id, ct);
        if (payout.VoidedAtUtc is not null)
            throw new AppException($"Payout {payout.PayoutNumber} has already been voided.");

        var branchId = _currentUser.BranchId
            ?? (await _db.Branches
                .Where(b => b.CompanyId == _currentUser.CompanyId)
                .OrderBy(b => b.Name)
                .Select(b => (Guid?)b.Id)
                .FirstOrDefaultAsync(ct))
            ?? throw new AppException("No branch is assigned to perform a till payout.");

        var account = await _db.ChartOfAccounts
            .SingleOrDefaultAsync(a => a.Id == payout.AccountId && a.CompanyId == payout.CompanyId && !a.IsDeleted, ct)
            ?? throw new AppException("The cash-out account for this payout is no longer available.");

        var cashAccount = await AutopostJournalWriter.GetAccountAsync(_db, _currentUser.CompanyId, "Cash", AccountType.Asset, ct);

        var journalNumber = await AutopostJournalWriter.GenerateJournalNumberAsync(_db, _currentUser.CompanyId, ct);
        var reversal = AutopostJournalWriter.BuildEntry(_currentUser.CompanyId, branchId, journalNumber,
            $"Void of cash payout {payout.PayoutNumber} — {payout.Reason}",
            new (Guid AccountId, decimal Debit, decimal Credit, string? Narration)[]
            {
                (cashAccount.Id, payout.Amount, 0m, $"Void of cash payout {payout.PayoutNumber}"),
                (account.Id, 0m, payout.Amount, $"Void of cash payout {payout.PayoutNumber}"),
            }, VoucherTypes.Reversal, payout.PayoutNumber);

        payout.VoidedAtUtc = DateTime.UtcNow;
        payout.ReversalEntryId = reversal.Id;
        _db.JournalEntries.Add(reversal);
        await _db.SaveChangesAsync(ct);

        await _auditLogger.LogAsync("Voided", "Sales.CashPayouts", payout.Id,
            $"voided till payout {payout.PayoutNumber} of Rs. {payout.Amount:0.00}", ct);
        await _auditLogger.LogAsync("Posted", "Accounting.JournalEntries", reversal.Id,
            $"auto-posted payout reversal {journalNumber} (Rs. {payout.Amount:0.00})", ct);

        return await ToDtoAsync(payout, ct);
    }

    private async Task<CashPayout> GetOwnedAsync(Guid id, CancellationToken ct)
        => await _db.CashPayouts.SingleOrDefaultAsync(
            p => p.Id == id && p.CompanyId == _currentUser.CompanyId && !p.IsDeleted, ct)
            ?? throw new AppException("Payout not found.");

    private async Task<PayoutDto> ToDtoAsync(CashPayout payout, CancellationToken ct)
    {
        var cashierName = payout.CashierUserId is { } uid
            ? await _db.Users.Where(u => u.Id == uid).Select(u => u.FullName).FirstOrDefaultAsync(ct)
            : null;
        var accountName = await _db.ChartOfAccounts
            .Where(a => a.Id == payout.AccountId)
            .Select(a => a.Name)
            .FirstOrDefaultAsync(ct) ?? "—";
        return new PayoutDto(
            payout.Id, payout.PayoutNumber, payout.PayoutDate, payout.PayoutDateUtc, payout.Amount, payout.Reason,
            payout.ReceivedByName, cashierName, payout.TerminalName,
            payout.AccountId, accountName, payout.JournalEntryId, payout.VoidedAtUtc);
    }

    private async Task<string> ResolveNextPayoutNumberAsync(CancellationToken ct)
    {
        var numbers = await _db.CashPayouts
            .Where(p => p.CompanyId == _currentUser.CompanyId)
            .Select(p => p.PayoutNumber)
            .ToListAsync(ct);
        var next = numbers
            .Select(n => n.StartsWith("PO-") && int.TryParse(n.AsSpan(3), out var num) ? num : 0)
            .DefaultIfEmpty(0)
            .Max() + 1;
        return $"PO-{next}";
    }
}