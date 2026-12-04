using System.IdentityModel.Tokens.Jwt;
using MasterPOS.Application.Common;
using MasterPOS.Infrastructure.Persistence;

namespace MasterPOS.Api.Auth;

/// <summary>
/// Reads <see cref="ICurrentUserContext"/> off the authenticated request's
/// JWT claims — the <c>companyId</c> claim and the standard <c>sub</c>
/// <see cref="JwtTokenService"/> puts on the token at login — plus the
/// ACTIVE BRANCH, which is not in the token: it arrives on every request as
/// <c>X-Branch-Id</c> so the switcher can change it without a re-login.
///
/// The header is never trusted as-is. It is validated against the caller's
/// OWN company (an id belonging to another company, a deleted or inactive
/// branch, a malformed value, or no header at all all fall back to the user's
/// default branch from the token), so a crafted header can neither read nor
/// write another tenant's or another location's data. Resolved once per
/// request and memoized in <c>HttpContext.Items</c>, because services read it
/// several times per call.
/// </summary>
public class HttpCurrentUserContext : ICurrentUserContext
{
    private const string BranchHeader = "X-Branch-Id";
    private const string BranchItemKey = "masterpos.resolvedBranchId";

    private readonly IHttpContextAccessor _accessor;

    public HttpCurrentUserContext(IHttpContextAccessor accessor) => _accessor = accessor;

    public Guid CompanyId => GetGuidClaim("companyId");

    public Guid UserId => GetGuidClaim(JwtRegisteredClaimNames.Sub);

    public Guid? BranchId => ResolveBranchId();

    private System.Security.Claims.ClaimsPrincipal CurrentUser
        => _accessor.HttpContext?.User ?? throw new InvalidOperationException("No authenticated request in scope.");

    private Guid? ResolveBranchId()
    {
        var claim = CurrentUser.FindFirst("branchId")?.Value;
        var fallback = claim is null ? (Guid?)null : Guid.Parse(claim);

        var http = _accessor.HttpContext;
        if (http is null) return fallback;
        if (http.Items.TryGetValue(BranchItemKey, out var cached)) return (Guid?)cached;

        var result = fallback;
        var raw = http.Request.Headers[BranchHeader].FirstOrDefault();
        if (Guid.TryParse(raw, out var requested))
        {
            // A scoped DbContext is available from the request's service provider.
            if (http.RequestServices.GetService(typeof(MasterPosDbContext)) is MasterPosDbContext db)
            {
                var valid = db.Branches.Any(b =>
                    b.Id == requested
                    && b.CompanyId == CompanyId
                    && !b.IsDeleted
                    && b.IsActive);
                if (valid) result = requested;
            }
        }

        http.Items[BranchItemKey] = result;
        return result;
    }

    private Guid GetGuidClaim(string claimType)
    {
        var value = CurrentUser.FindFirst(claimType)?.Value
            ?? throw new InvalidOperationException($"Claim '{claimType}' is missing from the current request.");
        return Guid.Parse(value);
    }
}
