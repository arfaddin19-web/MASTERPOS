using MasterPOS.Infrastructure.Persistence;

namespace MasterPOS.Api.Auth;

/// <summary>
/// Supplies the DbContext's branch filter with the branch the switcher
/// selected — read from <c>X-Branch-Id</c> on the request (see
/// <c>lib/branch.ts</c>), falling back to the login <c>branchId</c> claim.
///
/// THE RULE: <c>null</c> means "run UN_SCOPED", returned whenever there is
/// genuinely no caller to scope to — background scopes (no HttpContext) and
/// anonymous requests (no authenticated principal), mirroring
/// <see cref="HttpContextTenantProvider"/>.
///
/// WHY IT DOES NOT VALIDATE: <see cref="HttpCurrentUserContext"/> already
/// validates the header against the caller's company, and that validated
/// value is preferred whenever it has been resolved (it is memoized in
/// HttpContext.Items). Reading the raw header here as a second choice cannot
/// leak anything — the CompanyId filter still applies, so an unknown or
/// forged branch id can only ever produce an EMPTY result set, never another
/// tenant's or another location's rows. Writes are stamped from the validated
/// context, never from here.
/// </summary>
public sealed class HttpContextBranchProvider(IHttpContextAccessor accessor) : IBranchProvider
{
    private const string ResolvedItemKey = "masterpos.resolvedBranchId";
    private const string BranchHeader = "X-Branch-Id";

    public Guid? BranchId
    {
        get
        {
            var http = accessor.HttpContext;
            if (http?.User?.Identity?.IsAuthenticated != true) return null; // background / anonymous

            if (http.Items.TryGetValue(ResolvedItemKey, out var cached) && cached is Guid resolved)
                return resolved;

            var raw = http.Request.Headers[BranchHeader].FirstOrDefault();
            if (Guid.TryParse(raw, out var fromHeader)) return fromHeader;

            var claim = http.User.FindFirst("branchId")?.Value;
            return Guid.TryParse(claim, out var fromClaim) ? fromClaim : null;
        }
    }
}
