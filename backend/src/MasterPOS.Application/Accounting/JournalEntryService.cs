using MasterPOS.Application.Common;
using MasterPOS.Domain.Accounting;
using MasterPOS.Domain.Common;
using MasterPOS.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace MasterPOS.Application.Accounting;

public class JournalEntryService : IJournalEntryService
{
    private readonly MasterPosDbContext _db;
    private readonly ICurrentUserContext _currentUser;
    private readonly IAuditLogger _auditLogger;

    public JournalEntryService(MasterPosDbContext db, ICurrentUserContext currentUser, IAuditLogger auditLogger)
    {
        _db = db;
        _currentUser = currentUser;
        _auditLogger = auditLogger;
    }

    public async Task<JournalEntryDto> CreateAsync(CreateJournalEntryRequest request, CancellationToken ct = default)
    {
        var branchId = _currentUser.BranchId
            ?? throw new AppException("Your account has no default branch assigned.");

        var entry = new JournalEntry
        {
            CompanyId = _currentUser.CompanyId,
            BranchId = branchId,
            // A draft holds a throwaway number; the real JV- number is claimed
            // only when the entry posts balanced, so an abandoned draft never
            // consumes one from the manual sequence.
            JournalNumber = NewTemporaryNumber(),
            EntryDate = request.EntryDate,
            Narration = request.Narration,
            VoucherType = VoucherTypes.Journal,
            Status = DocumentStatus.Draft,
        };
        _db.JournalEntries.Add(entry);
        await _db.SaveChangesAsync(ct);
        return ToDto(await GetOwnedAsync(entry.Id, ct));
    }

    public async Task<JournalEntryDto> AddLineAsync(Guid journalEntryId, AddJournalEntryLineRequest request, CancellationToken ct = default)
    {
        var entry = await GetOwnedAsync(journalEntryId, ct);
        EnsureDraft(entry);
        ValidateLineAmounts(request.DebitAmount, request.CreditAmount);

        if (!await _db.ChartOfAccounts.AnyAsync(a => a.Id == request.AccountId && a.CompanyId == _currentUser.CompanyId && !a.IsDeleted, ct))
            throw new AppException("The selected account does not exist.");

        _db.JournalEntryLines.Add(new JournalEntryLine
        {
            JournalEntryId = entry.Id,
            AccountId = request.AccountId,
            DebitAmount = request.DebitAmount,
            CreditAmount = request.CreditAmount,
            LineNarration = request.LineNarration,
        });
        await _db.SaveChangesAsync(ct);
        return ToDto(await GetOwnedAsync(journalEntryId, ct));
    }

    public async Task<JournalEntryDto> RemoveLineAsync(Guid journalEntryId, Guid lineId, CancellationToken ct = default)
    {
        var entry = await GetOwnedAsync(journalEntryId, ct);
        EnsureDraft(entry);

        var line = entry.Lines.SingleOrDefault(l => l.Id == lineId)
            ?? throw new AppException("Journal entry line not found.");
        _db.JournalEntryLines.Remove(line);
        await _db.SaveChangesAsync(ct);
        return ToDto(await GetOwnedAsync(journalEntryId, ct));
    }

    public async Task<JournalEntryDto> PostAsync(Guid id, CancellationToken ct = default)
    {
        var entry = await GetOwnedAsync(id, ct);
        EnsureDraft(entry);
        if (entry.Lines.Count < 2)
            throw new AppException("A journal entry needs at least two lines before it can be posted.");

        var totalDebit = entry.Lines.Sum(l => l.DebitAmount);
        var totalCredit = entry.Lines.Sum(l => l.CreditAmount);
        if (totalDebit != totalCredit)
            throw new AppException($"This entry doesn't balance — total debit Rs. {totalDebit:0.00} vs total credit Rs. {totalCredit:0.00}.");

        if (IsTemporaryNumber(entry.JournalNumber))
            entry.JournalNumber = await GenerateManualNumberAsync(ct);
        entry.Status = DocumentStatus.Posted;
        await _db.SaveChangesAsync(ct);
        await _auditLogger.LogAsync("Posted", "Accounting.JournalEntries", entry.Id,
            $"posted journal entry {entry.JournalNumber} (Rs. {totalDebit:0.00})", ct);
        return ToDto(entry);
    }

    /// <summary>Replaces a posted journal's lines in place, keeping the same
    /// JV- number — so correcting a voucher never consumes a new one. The
    /// change is captured in the audit trail; drafts may also be updated and
    /// are posted on save (claiming their JV- number then).</summary>
    public async Task<JournalEntryDto> UpdateAsync(Guid id, UpdateJournalEntryRequest request, CancellationToken ct = default)
    {
        var entry = await GetOwnedAsync(id, ct);
        if (entry.Status == DocumentStatus.Cancelled)
            throw new AppException($"Journal entry {entry.JournalNumber} is Cancelled and can no longer be changed.");

        if (request.Lines.Count < 2)
            throw new AppException("A journal entry needs at least two lines.");

        foreach (var line in request.Lines)
        {
            ValidateLineAmounts(line.DebitAmount, line.CreditAmount);
            if (!await _db.ChartOfAccounts.AnyAsync(a => a.Id == line.AccountId && a.CompanyId == _currentUser.CompanyId && !a.IsDeleted, ct))
                throw new AppException("One of the selected accounts does not exist.");
        }

        var totalDebit = request.Lines.Sum(l => l.DebitAmount);
        var totalCredit = request.Lines.Sum(l => l.CreditAmount);
        if (totalDebit != totalCredit)
            throw new AppException($"This entry doesn't balance — total debit Rs. {totalDebit:0.00} vs total credit Rs. {totalCredit:0.00}.");

        _db.JournalEntryLines.RemoveRange(entry.Lines);
        entry.EntryDate = request.EntryDate;
        entry.Narration = request.Narration;
        entry.Lines.Clear();
        foreach (var line in request.Lines)
        {
            entry.Lines.Add(new JournalEntryLine
            {
                JournalEntryId = entry.Id,
                AccountId = line.AccountId,
                DebitAmount = line.DebitAmount,
                CreditAmount = line.CreditAmount,
                LineNarration = line.LineNarration,
            });
        }

        if (IsTemporaryNumber(entry.JournalNumber))
            entry.JournalNumber = await GenerateManualNumberAsync(ct);
        entry.Status = DocumentStatus.Posted;

        await _db.SaveChangesAsync(ct);
        await _auditLogger.LogAsync("Edited", "Accounting.JournalEntries", entry.Id,
            $"edited posted journal entry {entry.JournalNumber} (Rs. {totalDebit:0.00})", ct);
        return ToDto(await GetOwnedAsync(entry.Id, ct));
    }

    public async Task<JournalEntryDto> CancelAsync(Guid id, CancellationToken ct = default)
    {
        var entry = await GetOwnedAsync(id, ct);
        if (entry.Status != DocumentStatus.Draft)
            throw new AppException($"Journal entry {entry.JournalNumber} is {entry.Status} and can no longer be cancelled directly.");

        entry.Status = DocumentStatus.Cancelled;
        await _db.SaveChangesAsync(ct);
        await _auditLogger.LogAsync("Cancelled", "Accounting.JournalEntries", entry.Id, $"cancelled journal entry {entry.JournalNumber}", ct);
        return ToDto(entry);
    }

    public async Task<JournalEntryDto> VoidAsync(Guid id, CancellationToken ct = default)
    {
        var entry = await GetOwnedAsync(id, ct);
        if (entry.Status != DocumentStatus.Posted)
            throw new AppException($"Only a posted journal entry can be voided — it is currently {entry.Status}.");
        if (entry.ReversalEntryId != null)
            throw new AppException($"Journal entry {entry.JournalNumber} has already been voided.");

        var reversal = new JournalEntry
        {
            CompanyId = entry.CompanyId,
            BranchId = entry.BranchId,
            // Reversals live in the internal JE- space, never the manual JV- one.
            JournalNumber = await AutopostJournalWriter.GenerateJournalNumberAsync(_db, entry.CompanyId, ct),
            EntryDate = entry.EntryDate,
            Narration = $"Reversal of {entry.JournalNumber}",
            VoucherType = VoucherTypes.Reversal,
            SourceDocumentNumber = entry.JournalNumber,
            Status = DocumentStatus.Posted,
            ReversalEntryId = null,
        };
        foreach (var l in entry.Lines)
        {
            reversal.Lines.Add(new JournalEntryLine
            {
                AccountId = l.AccountId,
                DebitAmount = l.CreditAmount,
                CreditAmount = l.DebitAmount,
                LineNarration = l.LineNarration,
            });
        }
        _db.JournalEntries.Add(reversal);

        entry.Status = DocumentStatus.Cancelled;
        entry.ReversalEntryId = reversal.Id;

        await _db.SaveChangesAsync(ct);
        await _auditLogger.LogAsync("Voided", "Accounting.JournalEntries", entry.Id,
            $"voided journal entry {entry.JournalNumber} with reversal {reversal.JournalNumber}", ct);
        return ToDto(await GetOwnedAsync(entry.Id, ct));
    }

    public async Task<JournalEntryDto> GetAsync(Guid id, CancellationToken ct = default)
        => ToDto(await GetOwnedAsync(id, ct));

    public async Task<IReadOnlyList<JournalEntryDto>> ListAsync(string? status = null, CancellationToken ct = default)
    {
        var query = _db.JournalEntries
            .Include(j => j.Lines).ThenInclude(l => l.Account)
            .Where(j => j.CompanyId == _currentUser.CompanyId && !j.IsDeleted)
            .ForActiveBranch(_currentUser.BranchId);

        if (!string.IsNullOrWhiteSpace(status))
        {
            if (!Enum.TryParse<DocumentStatus>(status, ignoreCase: true, out var parsed))
                throw new AppException($"Unknown status '{status}'.");
            query = query.Where(j => j.Status == parsed);
        }

        var entries = await query.OrderByDescending(j => j.EntryDate).ToListAsync(ct);
        return entries.Select(ToDto).ToList();
    }

    /// <summary>Read-only peek of the number PostAsync will claim — the same
    /// max+1 over the JV- space, with nothing reserved, so the entry form can
    /// display it before the entry exists.</summary>
    public async Task<NextJournalNumberDto> GetNextNumberAsync(CancellationToken ct = default)
        => new(await GenerateManualNumberAsync(ct));

    private static void ValidateLineAmounts(decimal debit, decimal credit)
    {
        // Mirrors CK_JournalEntryLines_OneSided — validated here too so a bad
        // request gets a clear 400 instead of a raw SQL constraint error.
        var oneSided = (debit > 0 && credit == 0) || (credit > 0 && debit == 0);
        if (!oneSided)
            throw new AppException("Exactly one of Debit or Credit must be greater than zero, not both or neither.");
    }

    private static void EnsureDraft(JournalEntry entry)
    {
        if (entry.Status != DocumentStatus.Draft)
            throw new AppException($"Journal entry {entry.JournalNumber} is {entry.Status} and can no longer be changed.");
    }

    /// <summary>Issues the next manual Journal Voucher number from the JV-
    /// space only — auto-postings live in the separate JE- space and never
    /// touch it. Existing JE- entries are ignored, so the manual sequence
    /// simply starts at JV-001.</summary>
    private async Task<string> GenerateManualNumberAsync(CancellationToken ct)
    {
        const string prefix = "JV-";
        var companyId = _currentUser.CompanyId;
        var numbers = await _db.JournalEntries
            .Where(j => j.CompanyId == companyId && j.JournalNumber.StartsWith(prefix))
            .Select(j => j.JournalNumber)
            .ToListAsync(ct);

        var next = numbers
            .Select(n => int.TryParse(n.AsSpan(prefix.Length), out var num) ? num : 0)
            .DefaultIfEmpty(0)
            .Max() + 1;

        return $"{prefix}{next:D3}";
    }

    private const string TemporaryPrefix = "DRAFT-";

    private static string NewTemporaryNumber() => $"{TemporaryPrefix}{Guid.NewGuid():N}"[..18];

    private static bool IsTemporaryNumber(string number) => number.StartsWith(TemporaryPrefix, StringComparison.Ordinal);

    private async Task<JournalEntry> GetOwnedAsync(Guid id, CancellationToken ct)
    {
        var entry = await _db.JournalEntries
            .Include(j => j.Lines).ThenInclude(l => l.Account)
            .SingleOrDefaultAsync(j => j.Id == id && j.CompanyId == _currentUser.CompanyId && !j.IsDeleted, ct);
        return entry ?? throw new AppException("Journal entry not found.");
    }

    private static JournalEntryDto ToDto(JournalEntry j) => new(
        j.Id, j.JournalNumber, j.EntryDate, j.Narration, j.Status.ToString(),
        j.Lines.Sum(l => l.DebitAmount), j.Lines.Sum(l => l.CreditAmount),
        j.Lines.Select(l => new JournalEntryLineDto(l.Id, l.AccountId, l.Account.Name, l.DebitAmount, l.CreditAmount, l.LineNarration)).ToList());
}
