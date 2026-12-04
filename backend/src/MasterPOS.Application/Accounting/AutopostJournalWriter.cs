using MasterPOS.Domain.Accounting;
using MasterPOS.Domain.Common;
using MasterPOS.Domain.Masters;
using MasterPOS.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace MasterPOS.Application.Accounting;

/// <summary>Shared plumbing for automatic journal posting — Sales (created
/// when an order closes), Purchases (created when an invoice is posted) and
/// Payroll (already in PayrollRunService) — so the three writers stay
/// consistent: chart accounts are found or created on demand by name, and
/// journal numbers come from the same "JE-" space manual entries use.</summary>
public static class AutopostJournalWriter
{
    /// <summary>Finds a live chart account by name for this company, or
    /// creates one (non-system) when absent — the "auto" in auto-posting.
    /// A newly created (or pre-heal, parentless) auto-account is placed
    /// inside its group rather than at the chart's root, so the Chart of
    /// Accounts tree never grows orphans.</summary>
    public static async Task<ChartOfAccount> GetAccountAsync(
        MasterPosDbContext db, Guid companyId, string name, AccountType type, CancellationToken ct)
    {
        var account = await db.ChartOfAccounts
            .SingleOrDefaultAsync(a => a.CompanyId == companyId && !a.IsDeleted && a.Name == name, ct);

        // Install that has this code but not the rename migration yet: adopt
        // the historical row under its old name instead of creating a second,
        // empty ledger beside it.
        if (account is null && DefaultChartOfAccounts.TryLegacyAliasFor(name, out var legacyName))
        {
            account = await db.ChartOfAccounts
                .SingleOrDefaultAsync(a => a.CompanyId == companyId && !a.IsDeleted && a.Name == legacyName, ct);
            if (account is not null) account.Name = name;
        }

        var changed = false;
        if (account is not null)
        {
            // Self-heal: accounts auto-created before the reparent fix live at
            // the chart root. Only accounts this writer itself creates are
            // touched (TryGroupNameFor) — a root row the user made stays put.
            if (account.ParentAccountId is null && !account.IsGroup
                && DefaultChartOfAccounts.TryGroupNameFor(name, out var existingGroup))
            {
                var healed = await FindGroupAsync(db, companyId, existingGroup, ct);
                if (healed is not null)
                {
                    account.ParentAccountId = healed.Id;
                    changed = true;
                }
            }
            if (changed) await db.SaveChangesAsync(ct);
            return account;
        }

        var groupName = DefaultChartOfAccounts.GroupNameFor(name, type);
        var parent = await FindGroupAsync(db, companyId, groupName, ct);
        account = new ChartOfAccount
        {
            Id = Guid.NewGuid(),
            CompanyId = companyId,
            Name = name,
            AccountType = type,
            ParentAccountId = parent?.Id,
            IsGroup = false,
        };
        db.ChartOfAccounts.Add(account);
        await db.SaveChangesAsync(ct);
        return account;
    }

    private static Task<ChartOfAccount?> FindGroupAsync(
        MasterPosDbContext db, Guid companyId, string groupName, CancellationToken ct)
        => db.ChartOfAccounts
            .FirstOrDefaultAsync(
                a => a.CompanyId == companyId && !a.IsDeleted && a.IsGroup && a.Name == groupName, ct);

    /// <summary>Shares the manual entry numbering space — the same "JE-"
    /// prefix and default offset JournalEntryService uses — so auto and
    /// manual writers can never collide on a number.</summary>
    public static async Task<string> GenerateJournalNumberAsync(MasterPosDbContext db, Guid companyId, CancellationToken ct)
    {
        const string prefix = "JE-";
        var numbers = await db.JournalEntries
            .Where(j => j.CompanyId == companyId && j.JournalNumber.StartsWith(prefix))
            .Select(j => j.JournalNumber)
            .ToListAsync(ct);

        var next = numbers
            .Select(n => int.TryParse(n.AsSpan(prefix.Length), out var num) ? num : 0)
            .DefaultIfEmpty(400)
            .Max() + 1;

        return $"{prefix}{next}";
    }

    /// <summary>Issues the next payment/receipt voucher number from one shared
    /// counter per direction: 'PV-' for paid-out, 'RV-' for received-in. Like
    /// journals, the number is claimed in-process (existing rows + 1), so it
    /// is unique enough for a single-branch office and never reuses a number
    /// that was already vouched or reversed.</summary>
    public static async Task<string> GeneratePartyPaymentVoucherNumberAsync(
        MasterPosDbContext db, Guid companyId, PartyPaymentDirection direction, CancellationToken ct)
    {
        var prefix = direction == PartyPaymentDirection.Paid ? "PV-" : "RV-";
        var numbers = await db.PartyPayments
            .Where(p => p.CompanyId == companyId && p.VoucherNumber.StartsWith(prefix))
            .Select(p => p.VoucherNumber)
            .ToListAsync(ct);

        var next = numbers
            .Select(n => int.TryParse(n.AsSpan(prefix.Length), out var num) ? num : 0)
            .DefaultIfEmpty(400)
            .Max() + 1;

        return $"{prefix}{next}";
    }

    /// <summary>Builds an immediately-posted journal entry dated today. Each
    /// line is (AccountId, Debit, Credit, LineNarration) — exactly one of the
    /// amounts non-zero, and the caller guarantees debits == credits.</summary>
    public static JournalEntry BuildEntry(
        Guid companyId, Guid branchId, string journalNumber, string narration,
        IReadOnlyList<(Guid AccountId, decimal Debit, decimal Credit, string? Narration)> lines,
        string? voucherType = null, string? sourceDocumentNumber = null)
    {
        return BuildEntryWithSubLedgers(companyId, branchId, journalNumber, narration,
            lines.Select(l => (l.AccountId, (Guid?)null, l.Debit, l.Credit, l.Narration)).ToList(),
            voucherType, sourceDocumentNumber);
    }

    /// <summary>Same as <see cref="BuildEntry"/> but each line may name a
    /// sub-ledger (a child of its account) so the Ledger Report can report the
    /// head broken down by sub-ledger. Sub-ledger null = post to the head.</summary>
    public static JournalEntry BuildEntryWithSubLedgers(
        Guid companyId, Guid branchId, string journalNumber, string narration,
        IReadOnlyList<(Guid AccountId, Guid? SubLedgerId, decimal Debit, decimal Credit, string? Narration)> lines,
        string? voucherType = null, string? sourceDocumentNumber = null)
    {
        return new JournalEntry
        {
            Id = Guid.NewGuid(),
            CompanyId = companyId,
            BranchId = branchId,
            JournalNumber = journalNumber,
            EntryDate = DateOnly.FromDateTime(DateTime.UtcNow),
            Narration = narration,
            VoucherType = voucherType,
            SourceDocumentNumber = sourceDocumentNumber,
            Status = DocumentStatus.Posted,
            Lines = lines
                .Select(l => new JournalEntryLine
                {
                    Id = Guid.NewGuid(),
                    AccountId = l.AccountId,
                    SubLedgerAccountId = l.SubLedgerId,
                    DebitAmount = l.Debit,
                    CreditAmount = l.Credit,
                    LineNarration = l.Narration,
                })
                .ToList(),
        };
    }
}