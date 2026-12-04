using MasterPOS.Domain.Masters;

namespace MasterPOS.Domain.Accounting;

/// <summary>Exactly one of DebitAmount/CreditAmount is non-zero — enforced
/// by CK_JournalEntryLines_OneSided in the database, and worth validating
/// in the application layer too before it ever reaches SQL.</summary>
public class JournalEntryLine
{
    public Guid Id { get; set; }

    /// <summary>Owning company (tenant key) — the global query filter scopes
    /// every report that reads journal lines directly. Set by
    /// MasterPosDbContext's SaveChanges stamping from the parent entry.</summary>
    public Guid CompanyId { get; set; }

    public Guid JournalEntryId { get; set; }
    public Guid AccountId { get; set; }
    public decimal DebitAmount { get; set; }
    public decimal CreditAmount { get; set; }
    public string? LineNarration { get; set; }

    /// <summary>Optional child of <see cref="AccountId"/> this line was posted
    /// under, so the Ledger Report can break a head down by sub-ledger without
    /// re-deriving it from the source document. Null for lines that post straight
    /// to the head (and for every auto-posted line that has no sub-ledger).</summary>
    public Guid? SubLedgerAccountId { get; set; }

    public JournalEntry JournalEntry { get; set; } = null!;
    public ChartOfAccount Account { get; set; } = null!;
    public ChartOfAccount? SubLedgerAccount { get; set; }
}
