namespace MasterPOS.Application.Auth;

/// <summary>Branded-host resolution result: the tenant whose address the
/// request arrived on (subdomain = company slug), for hiding the org field
/// and naming the business on the login screen.</summary>
public sealed record HostTenantInfo(string Slug, string Name);

/// <summary>
/// Answers "which company is this login for?" BEFORE any user lookup runs
/// (SAAS-ROADMAP §4.5, decision D2).
///
/// The implementation is chosen at startup from <c>Deployment:Mode</c>
/// (§4.2 rule 2 — mode forks live at the edges, chosen in Program.cs):
///
///   <c>OnPremTenantResolver</c>  → returns null: one company per install,
///                                  the org field is hidden, and login keeps
///                                  its original username-only lookup.
///                                  <paramref name="host"/> is IGNORED —
///                                  byte-for-byte the Phase-1 behaviour.
///   <c>CloudTenantResolver</c>   → HOST FIRST: a branded subdomain
///                                  (<c>kathmanducafe.mpossoftware.com</c>)
///                                  names the tenant, so the client never
///                                  types an org code (11/24/2026, the
///                                  "clients won't love the org field"
///                                  requirement). Falls back to the org-code
///                                  field when the host carries no tenant
///                                  (apex domain, bare IP, unknown label),
///                                  with the same §4.6 message discipline.
///
/// Returning null means "do not scope the lookup"; returning a Guid means
/// "only a user of THIS company may match". AuthService then scopes the
/// username query accordingly — which is what makes two tenants sharing the
/// username <c>admin</c> safe (§4.6: the unique index is (CompanyId,
/// Username), so the schema always allowed it; only the lookup was wrong).
/// </summary>
public interface ITenantResolver
{
    /// <summary>Company the login attempt targets, or null when no scoping
    /// applies. <paramref name="host"/> is the request's Host header (what
    /// address the browser actually opened); <paramref name="org"/> is the
    /// login form's field. Throws <see cref="Common.AppException"/> (→ 401
    /// with the message) when Cloud mode can resolve neither.</summary>
    Task<Guid?> ResolveAsync(string? org, string? host, CancellationToken ct = default);

    /// <summary>Tenant carried by the request HOST alone, or null — used by
    /// <c>/api/app-info/version</c> so the login page can hide the org
    /// field and brand itself BEFORE anyone types anything. OnPrem: always
    /// null (the field never appears there either way).</summary>
    Task<HostTenantInfo?> ResolveHostAsync(string? host, CancellationToken ct = default);
}
