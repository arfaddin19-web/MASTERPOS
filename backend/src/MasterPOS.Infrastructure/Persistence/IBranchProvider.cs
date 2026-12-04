namespace MasterPOS.Infrastructure.Persistence;

/// <summary>
/// The branch whose rows the current unit of work may see, or <c>null</c> for
/// no branch scoping at all — the branch-side twin of <see cref="ITenantProvider"/>.
///
/// WHY THIS EXISTS (branch = mini-company): <see cref="MasterPosDbContext"/>
/// installs a global query filter on the masters a branch owns (items,
/// parties, ledgers). A filter needs a value, and the value differs per
/// request — but the DbContext lives in Infrastructure, which references only
/// Domain, so it cannot see Application's <c>ICurrentUserContext</c>. The Api
/// layer supplies it; every other host (Migrator, design-time factory, tests
/// building a context directly) passes none and gets an unscoped context.
///
/// <c>null</c> = NO filtering, and that is deliberate for: background
/// services (no HttpContext), anonymous requests (login/setup must see every
/// branch), and schema work. A row whose <c>BranchId</c> is NULL is treated
/// as SHARED and stays visible in every branch.
/// </summary>
public interface IBranchProvider
{
    /// <summary>Branch to scope queries to, or null to run unscoped.</summary>
    Guid? BranchId { get; }
}
