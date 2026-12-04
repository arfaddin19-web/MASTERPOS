using MasterPOS.Domain.Accounting;

namespace MasterPOS.Application.Accounting;

/// <summary>
/// Branch scoping for JOURNAL reads — deliberately a helper applied at the
/// call sites rather than the global <c>HasQueryFilter</c> the masters use.
///
/// WHY NOT A GLOBAL FILTER: <c>IX_JournalEntries_CompanyId_JournalNumber</c>
/// is UNIQUE PER COMPANY, and <c>JournalEntryService.GenerateManualNumberAsync</c>
/// (plus the autopost writer) issues the next number by taking max+1 over the
/// company's <c>JV-</c>/<c>JE-</c> space. Put <see cref="JournalEntry"/> into
/// the DbContext's branch-scoped set and that scan becomes branch-local, so
/// two branches both compute <c>JV-001</c> — the second one to post dies on
/// the unique index. Voucher numbers stay a company-wide sequence BY DESIGN;
/// only what a branch SEES narrows.
///
/// Scope the listing/report reads instead: the branch's own vouchers, plus any
/// legacy row stamped <c>Guid.Empty</c> (the column is non-nullable, so an
/// unowned row reads as empty rather than NULL — it must stay visible, never
/// hidden, the same rule the master filters follow).
/// </summary>
public static class JournalEntryScope
{
    /// <summary>Narrows a voucher listing to the active branch. A null branch
    /// (background/anonymous, or a user with no default) leaves it untouched,
    /// so single-branch installs behave exactly as before.</summary>
    public static IQueryable<JournalEntry> ForActiveBranch(
        this IQueryable<JournalEntry> query, Guid? activeBranch)
        => activeBranch is { } branch
            ? query.Where(e => e.BranchId == branch || e.BranchId == Guid.Empty)
            : query;

    /// <summary>The same narrowing for a query rooted at <c>JournalEntryLines</c>
    /// (Journal Register, line-level reports).</summary>
    public static IQueryable<JournalEntryLine> ForActiveBranch(
        this IQueryable<JournalEntryLine> query, Guid? activeBranch)
        => activeBranch is { } branch
            ? query.Where(l => l.JournalEntry.BranchId == branch
                            || l.JournalEntry.BranchId == Guid.Empty)
            : query;
}
