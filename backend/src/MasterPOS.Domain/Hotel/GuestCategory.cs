using MasterPOS.Domain.Common;

namespace MasterPOS.Domain.Hotel;

/// <summary>Guest Category master (design recap 3.3): Nepali, SAARC, Foreign...
/// <see cref="CurrencyId"/> is the currency rates are quoted in for this
/// category (NPR for Nepali, USD for Foreign, ...).</summary>
public class GuestCategory : CompanyOwnedEntity
{
    public string Name { get; set; } = null!;

    /// <summary>Optional preset code (DOMESTIC / SAARC / INTERNATIONAL) — the
    /// key the nationality mapper looks up when a booking leaves the category
    /// blank (parked item, decided 12/15/2026). Null for hand-made
    /// categories; unique per company when present.</summary>
    public string? Code { get; set; }

    public Guid CurrencyId { get; set; }
    public bool IsActive { get; set; } = true;

    public Currency Currency { get; set; } = null!;
}
