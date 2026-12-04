using MasterPOS.Domain.Auth;

namespace MasterPOS.Application.Auth;

/// <summary>
/// Issues the signed access token for an authenticated user. Implemented in
/// the Api layer, where the signing key / issuer / audience configuration
/// lives — Application stays unaware of JWT specifics.
/// </summary>
public interface ITokenService
{
    (string Token, DateTime ExpiresAtUtc) CreateAccessToken(User user, string roleName);

    /// <summary>Phase 3 print-agent credential (PRINT-AGENT-PROTOCOL §4.2):
    /// a long-lived token scoped to one (company, branch, device) triple and
    /// tagged <c>typ=agent</c> so the global AgentTokenGuard keeps it off
    /// every user endpoint. Long expiry is safe because revocation is the
    /// DeviceBindings row, checked per request — not the token clock.</summary>
    (string Token, DateTime ExpiresAtUtc) CreateAgentToken(
        Guid agentId, Guid companyId, Guid branchId, string deviceId);

    /// <summary>Public-website session credential: the anonymous visitor's
    /// browser calls <c>POST /api/web/session</c>, which resolves the tenant
    /// from the request HOST (branded subdomain) and mints THIS token for the
    /// tenant's website service user.
    ///
    /// It exists because the service layer reads identity off claims —
    /// <c>ICurrentUserContext</c> throws on an anonymous principal and
    /// <c>ITenantProvider</c> deliberately returns null (= unscoped, sees
    /// every company) for one. Handing the browser a real, tenant-scoped
    /// principal is what lets the existing order pipeline run unchanged: the
    /// DbContext scopes itself, <c>Order.CashierUserId</c> and the audit trail
    /// get a genuine <c>Auth.Users</c> id (the print agent's
    /// <c>FK_AuditTrail_Users</c> 500 taught that lesson), and no call site is
    /// touched.
    ///
    /// Tagged <c>typ=web</c> so WebTokenGuardFilter refuses it on every
    /// non-web endpoint, and <c>role=Web</c> so web endpoints can demand it
    /// while refusing ordinary staff tokens. Short expiry: a visitor only
    /// needs long enough to browse and check out, and a fresh session is one
    /// anonymous POST away.</summary>
    (string Token, DateTime ExpiresAtUtc) CreateWebToken(
        Guid webUserId, Guid companyId, Guid branchId, string? email);
}
