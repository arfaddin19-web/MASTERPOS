using MasterPOS.Infrastructure.Persistence;

namespace MasterPOS.Application.Auth;

/// <summary>
/// OnPrem tenant resolution (the DEFAULT — §4.2 rule 3: every fallback
/// assumes local-server unless the cloud config says otherwise).
///
/// One company per install (SetupService enforces it), the org field is
/// hidden on the login form, and every existing client sends nothing — so
/// resolution returns null and <see cref="AuthService"/> keeps the original
/// username-only lookup byte-for-byte. Upgrading an existing install must be
/// a no-op, and this class is where that guarantee lives.
///
/// The branded-host path added for Cloud (11/24/2026) is deliberately a
/// no-op here too: an OnPrem box behind a LAN name like `pos.shop.local`
/// must NOT suddenly start resolving tenants from its hostname — there is
/// exactly one company, and nothing about the request address changes that.
/// </summary>
public sealed class OnPremTenantResolver : ITenantResolver
{
    public Task<Guid?> ResolveAsync(string? org, string? host, CancellationToken ct = default)
        => Task.FromResult<Guid?>(null);

    public Task<HostTenantInfo?> ResolveHostAsync(string? host, CancellationToken ct = default)
        => Task.FromResult<HostTenantInfo?>(null);
}
