using System.Security.Cryptography;
using System.Text;
using Microsoft.Extensions.Configuration;

namespace MasterPOS.Api.Web;

/// <summary>
/// The <c>WebOrders</c> configuration section — the switches behind the two
/// public website endpoints (<c>GET /api/web/menu</c>, <c>POST /api/web/orders</c>).
///
/// Loaded ONCE at boot into a singleton, exactly like <c>PrintQueueMode</c>:
/// the values decide whether an install accepts website orders at all, so
/// reading them per-request would make one config change behave differently
/// across a single burst of traffic.
///
/// Defaults are the OFF state (Enabled = false, no key) — an install that has
/// never heard of the website answers 404 on both routes, so nothing about the
/// public surface changes until someone deliberately turns it on.
/// </summary>
public sealed class WebOrderOptions
{
    /// <summary>Master switch. False (the default) = 404 on both routes.</summary>
    public bool Enabled { get; private init; }

    /// <summary>Shared key the website must present. Empty = no key matches,
    /// so Enabled-without-key refuses every order (fail closed, not open).</summary>
    public string SiteKey { get; private init; } = string.Empty;

    /// <summary>Company that owns the website orders. Blank = resolve from the
    /// request host (Cloud), else the install's only company (OnPrem).</summary>
    public Guid? CompanyId { get; private init; }

    /// <summary>Branch the orders open on. Blank = the company's primary
    /// branch, else its only branch.</summary>
    public Guid? BranchId { get; private init; }

    /// <summary>Orders per 5 minutes per client IP for POST /api/web/orders.
    /// Kept in config so a busy lunch hour can be tuned without a rebuild —
    /// and so the test suite can lift it above its own request count.</summary>
    public int MaxOrdersPerWindow { get; private init; } = 20;

    public static WebOrderOptions Load(IConfiguration configuration)
    {
        var section = configuration.GetSection("WebOrders");
        var max = section.GetValue<int?>("MaxOrdersPerWindow") ?? 20;

        return new WebOrderOptions
        {
            Enabled = section.GetValue<bool?>("Enabled") ?? false,
            SiteKey = section["SiteKey"]?.Trim() ?? string.Empty,
            CompanyId = ParseGuid(section["CompanyId"]),
            BranchId = ParseGuid(section["BranchId"]),
            // A zero/negative window would lock the endpoint out entirely for
            // everyone including the shop's own customers — floor it.
            MaxOrdersPerWindow = max > 0 ? max : 20,
        };
    }

    private static Guid? ParseGuid(string? raw)
        => Guid.TryParse(raw, out var id) && id != Guid.Empty ? id : null;

    /// <summary>
    /// Constant-time comparison of the presented key against the configured
    /// one. A plain <c>==</c> leaks the position of the first wrong byte and
    /// lets a caller walk the key; length is compared up-front (the only
    /// remaining signal) because the SDK's fixed-time compare needs equal
    /// lengths.
    /// </summary>
    public bool KeyMatches(string? presented)
    {
        if (!Enabled || SiteKey.Length == 0) return false;

        var expected = Encoding.UTF8.GetBytes(SiteKey);
        var actual = Encoding.UTF8.GetBytes(presented ?? string.Empty);
        if (actual.Length != expected.Length) return false;

        return CryptographicOperations.FixedTimeEquals(actual, expected);
    }
}
