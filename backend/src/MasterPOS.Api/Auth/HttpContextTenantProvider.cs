using MasterPOS.Application.Common;
using MasterPOS.Infrastructure.Persistence;

namespace MasterPOS.Api.Auth;

/// <summary>
/// Supplies the DbContext's tenant filter with the caller's company, read
/// off the JWT <c>companyId</c> claim (SAAS-ROADMAP Phase 1).
///
/// THE RULE: <c>null</c> means "run UN_SCOPED" and it is returned whenever
/// there is genuinely no caller to scope to — this is the opposite of
/// <see cref="ICurrentUserContext"/>, which THROWS outside a request. The
/// distinction matters because three legitimate paths must see every company:
///
///   1. background scopes (print drainer, retention sweep) — no HttpContext;
///   2. ANONYMOUS requests (login must look a user up across companies, setup
///      must see whether any company exists, license reads a file) — a
///      HttpContext exists but the principal is unauthenticated, so there is
///      no companyId claim to read;
///   3. any request whose token predates the claim (defensive: unscoped is
///      the pre-Phase-1 behaviour every install ran with).
///
/// An AUTHENTICATED request always has the claim — JwtTokenService mints it
/// unconditionally — so scoping is not something a client can opt out of by
/// withholding it: withholding it makes the request anonymous, and the
/// endpoints that matter are [Authorize]-gated anyway.
///
/// Registered scoped in Program.cs alongside ICurrentUserContext.
/// </summary>
public sealed class HttpContextTenantProvider(IHttpContextAccessor accessor) : ITenantProvider
{
    public Guid? CompanyId
    {
        get
        {
            var user = accessor.HttpContext?.User;
            if (user?.Identity?.IsAuthenticated != true) return null; // background / anonymous

            var raw = user.FindFirst("companyId")?.Value;
            return Guid.TryParse(raw, out var id) ? id : null; // defensive: unscoped, never throw
        }
    }
}
