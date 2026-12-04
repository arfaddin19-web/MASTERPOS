using System.Linq.Expressions;

namespace MasterPOS.Application.Common;

/// <summary>
/// Branch scoping for DOCUMENT reads (purchase invoices/returns, stock
/// adjustments/transfers/settlements) — the same call-site pattern as
/// <c>JournalEntryScope</c>, for the same reason.
///
/// WHY NOT THE GLOBAL FILTER the masters use: every one of these tables has a
/// COMPANY-WIDE unique document number
/// (<c>IX_PurchaseInvoices_CompanyId_InvoiceNumber</c>, and so on), and the
/// generator behind it keeps a shared per-company <c>BillSerialCounter</c> that
/// it REPAIRS by scanning existing documents for the highest serial
/// (<c>ResolvePICounterAsync</c>, <c>ResolveCounterAsync</c>, …). Scope that
/// scan and a branch whose counter has drifted would compute a serial another
/// branch already owns — the duplicate-number bug the heal exists to prevent.
///
/// The same tables also back cross-branch SAFETY CHECKS that must see
/// everything: <c>PartyService</c> refuses to delete a party that has any
/// purchase history, and <c>LookupServices</c> refuses to delete a warehouse
/// that has adjustments or transfers. A global filter would let a user in
/// branch B delete a party whose history lives in branch A.
///
/// So: scope the LISTINGS and REPORTS (what a branch should see) explicitly,
/// and leave generators, heal-scans and guards company-wide. All five entities
/// carry a non-nullable <c>BranchId</c>, so an unowned legacy row reads as
/// <c>Guid.Empty</c> rather than NULL — it stays visible, never hidden, the
/// same rule the master filters follow.
/// </summary>
public static class DocumentScope
{
    /// <summary>Narrows a document query to the active branch. A null branch
    /// (background/anonymous, or a user with no default) leaves it untouched,
    /// so single-branch installs behave exactly as before.</summary>
    public static IQueryable<T> ForActiveBranch<T>(
        this IQueryable<T> query,
        Guid? activeBranch,
        Expression<Func<T, Guid>> branchOf)
    {
        if (activeBranch is not { } branch) return query;

        var parameter = branchOf.Parameters[0];
        var body = Expression.Or(
            Expression.Equal(branchOf.Body, Expression.Constant(branch)),
            Expression.Equal(branchOf.Body, Expression.Constant(Guid.Empty)));
        return query.Where(Expression.Lambda<Func<T, bool>>(body, parameter));
    }
}
