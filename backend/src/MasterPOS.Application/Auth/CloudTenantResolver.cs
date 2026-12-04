using MasterPOS.Application.Common;
using MasterPOS.Domain.Core;
using MasterPOS.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace MasterPOS.Application.Auth;

/// <summary>
/// Cloud tenant resolution (roadmap §4.5 + the 11/24/2026 branded-host
/// addition): the tenant comes from the request's HOST when it carries one —
/// <c>kathmanducafe.mpossoftware.com</c> → company slug `kathmanducafe` —
/// so a client's staff open THEIR address and type only username+password
/// (the requirement: clients won't tolerate an org-code field, and shared
/// usernames across clients must never land anyone in another business).
/// The host is derived server-side from the Host header the browser sent to
/// open that address — a forged host gains nothing: the username lookup is
/// still scoped to the resolved company, so wrong-tenant credentials simply
/// do not match (same security property as the org field).
///
/// Falls back to the ORG FIELD whenever the host names no tenant: apex
/// domain, bare IP (the first label of an IP is all digits — rejected),
/// `www`, unknown/oversized labels. Then the Phase-1 rules apply verbatim:
///
///   • no org code at all → "Organisation code is required." A missing field
///     is a client bug the operator can fix, and it leaks nothing;
///   • org code that matches nothing → "Invalid username or password." NEVER
///     "company not found": distinguishing those two is exactly how an
///     attacker maps your tenant list, so the unknown-slug case is folded
///     into the same vague rejection a wrong password gets.
///
/// The lookup runs against <c>Companies</c>, which carries no CompanyId (it
/// IS the tenant root), so the global query filter never hides a candidate
/// from this resolution — by design: login must see every company to pick one.
/// </summary>
public sealed class CloudTenantResolver(MasterPosDbContext db) : ITenantResolver
{
    public async Task<Guid?> ResolveAsync(string? org, string? host, CancellationToken ct = default)
    {
        // Branded host wins: the address the browser opened names the
        // tenant, the org field is hidden on that page, and a stale/wrong
        // org value typed by hand cannot redirect the login elsewhere.
        var byHost = await FindByHostAsync(host, ct);
        if (byHost is not null)
            return byHost.Id;

        if (string.IsNullOrWhiteSpace(org))
            throw new AppException("Organisation code is required.");

        // Trim + lowercase on the way in: slugs are stored lowercase by
        // convention, and SQL Server's default CI collation backs the
        // comparison even if a row ever isn't.
        var slug = org.Trim().ToLowerInvariant();

        var company = await db.Companies
            // No-op today (Companies carries no CompanyId, so no filter is
            // installed on it) — kept so this query stays correct even if the
            // tenant root ever gains a scoping column, and to state loudly
            // that resolution is deliberately cross-tenant.
            .IgnoreQueryFilters()
            .SingleOrDefaultAsync(c => c.Slug == slug && !c.IsDeleted, ct);

        // Same vague message as a wrong password — see the class remarks.
        if (company is null)
            throw new AppException("Invalid username or password.");

        return company.Id;
    }

    public async Task<HostTenantInfo?> ResolveHostAsync(string? host, CancellationToken ct = default)
    {
        var company = await FindByHostAsync(host, ct);
        return company is null ? null : new HostTenantInfo(company.Slug ?? string.Empty, company.Name);
    }

    private async Task<Company?> FindByHostAsync(string? host, CancellationToken ct)
    {
        var label = ExtractLabel(host);
        if (label is null)
            return null;
        return await db.Companies
            .IgnoreQueryFilters()
            .SingleOrDefaultAsync(c => c.Slug == label && !c.IsDeleted, ct);
    }

    /// <summary>First DNS label of the host as a candidate company slug, or
    /// null when the host cannot name a tenant. Guards, in order: empty /
    /// `www` (the apex convention), >50 chars (the column limit), leading or
    /// trailing hyphen, anything outside [a-z0-9-] (covers bare IPs —
    /// `163.47…` fails the all-digits rule — unicode, and junk), and
    /// all-digit labels. An UNRESOLVED-but-well-formed label (apex
    /// `mpossoftware.com` → "mpossoftware") falls through to the org field
    /// rather than erroring, so the generic login keeps working on any
    /// hostname.</summary>
    internal static string? ExtractLabel(string? host)
    {
        if (string.IsNullOrWhiteSpace(host))
            return null;

        var h = host.Trim().ToLowerInvariant();
        var colon = h.IndexOf(':');
        if (colon >= 0)
            h = h[..colon]; // Host header may carry :port

        var label = h.Split('.')[0];
        if (label.Length is 0 or > 50)
            return null;
        if (label is "www")
            return null;
        if (label[0] == '-' || label[^1] == '-')
            return null;
        foreach (var c in label)
        {
            var ok = (c >= 'a' && c <= 'z') || (c >= '0' && c <= '9') || c == '-';
            if (!ok)
                return null;
        }
        if (label.All(char.IsDigit))
            return null; // first octet of a bare IP / sslip's IP prefix
        return label;
    }
}
