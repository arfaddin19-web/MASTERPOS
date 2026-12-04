using MasterPOS.Application.Common;
using MasterPOS.Domain.Common;
using MasterPOS.Domain.Masters;
using MasterPOS.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace MasterPOS.Application.Accounting;

public class ChartOfAccountService : IChartOfAccountService
{
    private readonly MasterPosDbContext _db;
    private readonly ICurrentUserContext _currentUser;

    public ChartOfAccountService(MasterPosDbContext db, ICurrentUserContext currentUser)
    {
        _db = db;
        _currentUser = currentUser;
    }

    public async Task<ChartOfAccountDto> CreateAsync(UpsertChartOfAccountRequest request, CancellationToken ct = default)
    {
        var accountType = await ValidateAsync(request, id: null, ct);
        var account = new ChartOfAccount
        {
            CompanyId = _currentUser.CompanyId,
            Name = request.Name,
            AccountType = accountType,
            ParentAccountId = request.ParentAccountId,
            IsGroup = request.IsGroup,
        };
        _db.ChartOfAccounts.Add(account);
        await _db.SaveChangesAsync(ct);
        return ToDto(await GetOwnedAsync(account.Id, ct));
    }

    public async Task<ChartOfAccountDto> UpdateAsync(Guid id, UpsertChartOfAccountRequest request, CancellationToken ct = default)
    {
        var accountType = await ValidateAsync(request, id, ct);
        var account = await GetOwnedAsync(id, ct);
        if (account.IsSystemAccount)
            throw new AppException($"'{account.Name}' is a system account and can't be edited.");

        account.Name = request.Name;
        account.AccountType = accountType;
        account.ParentAccountId = request.ParentAccountId;
        account.IsGroup = request.IsGroup;
        await _db.SaveChangesAsync(ct);
        return ToDto(await GetOwnedAsync(id, ct));
    }

    public async Task DeleteAsync(Guid id, CancellationToken ct = default)
    {
        var account = await GetOwnedAsync(id, ct);
        if (account.IsSystemAccount)
            throw new AppException($"'{account.Name}' is a system account and can't be deleted.");

        var inUse = await _db.JournalEntryLines.AnyAsync(l => l.AccountId == id, ct)
            || await _db.OpeningBalances.AnyAsync(o => o.AccountId == id, ct)
            || await _db.ChartOfAccounts.AnyAsync(a => a.ParentAccountId == id && !a.IsDeleted, ct);
        if (inUse)
            throw new AppException($"'{account.Name}' is in use (journal entries, opening balances, or child accounts) and can't be deleted.");

        account.IsDeleted = true;
        await _db.SaveChangesAsync(ct);
    }

    public async Task<IReadOnlyList<ChartOfAccountDto>> ListAsync(CancellationToken ct = default)
    {
        var accounts = await _db.ChartOfAccounts
            .Include(a => a.ParentAccount)
            .Where(a => a.CompanyId == _currentUser.CompanyId && !a.IsDeleted)
            .OrderBy(a => a.AccountType).ThenBy(a => a.Name)
            .ToListAsync(ct);
        return accounts.Select(ToDto).ToList();
    }

    public async Task<IReadOnlyList<ChartOfAccountDto>> SeedDefaultsAsync(CancellationToken ct = default)
    {
        var existing = await _db.ChartOfAccounts
            .Where(a => a.CompanyId == _currentUser.CompanyId && !a.IsDeleted)
            .ToListAsync(ct);

        if (existing.Count > 0)
        {
            var ids = existing.Select(a => a.Id).ToHashSet();
            var hasJournalLines = await _db.JournalEntryLines.AnyAsync(l => ids.Contains(l.AccountId), ct);
            var hasOpeningBalances = await _db.OpeningBalances
                .Where(o => o.AccountId != null && ids.Contains(o.AccountId!.Value))
                .AnyAsync(ct);
            var hasChildren = await _db.ChartOfAccounts
                .Where(c => c.ParentAccountId != null && ids.Contains(c.ParentAccountId!.Value) && !c.IsDeleted)
                .AnyAsync(ct);

            if (hasJournalLines || hasOpeningBalances || hasChildren)
                throw new AppException("Chart of Accounts has entries in use (journal lines, opening balances, or child accounts) — cannot reseed.");

            _db.ChartOfAccounts.RemoveRange(existing);
            await _db.SaveChangesAsync(ct);
        }

        // The same default chart a fresh company is given at first-time
        // setup (see DefaultChartOfAccounts) — recreated here verbatim.
        // Owned by the branch the caller is working in: a reseed must not
        // dump a branch-shared chart into every branch (branch = mini-company).
        await DefaultChartOfAccounts.SeedAsync(_db, _currentUser.CompanyId, _currentUser.BranchId, ct);

        return await ListAsync(ct);
    }

    private async Task<AccountType> ValidateAsync(UpsertChartOfAccountRequest request, Guid? id, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(request.Name))
            throw new AppException("Name is required.");
        if (await _db.ChartOfAccounts.AnyAsync(a => a.CompanyId == _currentUser.CompanyId && !a.IsDeleted && a.Id != id && a.Name == request.Name, ct))
            throw new AppException($"An account named '{request.Name}' already exists.");
        if (!Enum.TryParse<AccountType>(request.AccountType, ignoreCase: true, out var accountType))
            throw new AppException($"Unknown account type '{request.AccountType}'.");
        if (request.ParentAccountId is { } parentId)
        {
            if (parentId == id)
                throw new AppException("An account can't be its own parent.");
            var parent = await _db.ChartOfAccounts
                .Include(p => p.ParentAccount)
                .SingleOrDefaultAsync(a => a.Id == parentId && a.CompanyId == _currentUser.CompanyId && !a.IsDeleted, ct)
                ?? throw new AppException("The selected parent account does not exist.");

            // Strict three-tier chart: group → ledger → sub-ledger.
            if (request.IsGroup && !parent.IsGroup)
                throw new AppException("A ledger group can only sit under another group (or at the top level).");

            if (!request.IsGroup && !parent.IsGroup)
            {
                // Sub-ledger: the parent must itself be a plain ledger (sitting
                // under a group), not another sub-ledger, keeping the chart at
                // exactly three tiers.
                if (parent.ParentAccount is { } grandparent && !grandparent.IsGroup)
                    throw new AppException("Only three tiers are supported — a sub-ledger cannot itself have sub-ledgers. Pick a ledger that sits directly under a group.");
                if (id is { } accountId)
                {
                    var hasChildren = await _db.ChartOfAccounts.AnyAsync(a => a.ParentAccountId == accountId && !a.IsDeleted, ct);
                    if (hasChildren)
                        throw new AppException("This account already has child accounts — it can't be re-parented into a sub-ledger.");
                }
            }
        }
        return accountType;
    }

    private async Task<ChartOfAccount> GetOwnedAsync(Guid id, CancellationToken ct)
    {
        var account = await _db.ChartOfAccounts
            .Include(a => a.ParentAccount)
            .SingleOrDefaultAsync(a => a.Id == id && a.CompanyId == _currentUser.CompanyId && !a.IsDeleted, ct);
        return account ?? throw new AppException("Account not found.");
    }

    private static ChartOfAccountDto ToDto(ChartOfAccount a) => new(
        a.Id, a.Name, a.AccountType.ToString(), a.ParentAccountId, a.ParentAccount?.Name, a.IsSystemAccount, a.IsGroup);
}
