using Microsoft.Extensions.Configuration;

namespace MasterPOS.Api.Web;

/// <summary>
/// The <c>BookingEngine</c> configuration section — the switch behind the
/// public booking page (<c>/book</c> → <c>/api/booking/*</c>).
///
/// Loaded ONCE at boot into a singleton, exactly like <see cref="WebOrderOptions"/>:
/// the values decide whether an install accepts online bookings at all, so
/// reading them per-request would make one config change behave differently
/// across a single burst of traffic.
///
/// Defaults are the OFF state — an install that never asked for online
/// booking answers 404 on both routes, so nothing about the public surface
/// changes until someone deliberately turns it on
/// (<c>appsettings.Local.json</c> → <c>BookingEngine:Enabled = true</c>).
/// </summary>
public sealed class BookingEngineOptions
{
    /// <summary>Master switch. False (the default) = 404 on both routes.</summary>
    public bool Enabled { get; private init; }

    /// <summary>Company the bookings are for. Blank = the install's only
    /// company (OnPrem is single-company by construction).</summary>
    public Guid? CompanyId { get; private init; }

    /// <summary>Branch bookings are routed to. Blank = the company's primary
    /// branch, else its only branch.</summary>
    public Guid? BranchId { get; private init; }

    public static BookingEngineOptions Load(IConfiguration configuration)
    {
        var section = configuration.GetSection("BookingEngine");

        return new BookingEngineOptions
        {
            Enabled = section.GetValue<bool?>("Enabled") ?? false,
            CompanyId = ParseGuid(section["CompanyId"]),
            BranchId = ParseGuid(section["BranchId"]),
        };
    }

    private static Guid? ParseGuid(string? raw)
        => Guid.TryParse(raw, out var id) && id != Guid.Empty ? id : null;
}
