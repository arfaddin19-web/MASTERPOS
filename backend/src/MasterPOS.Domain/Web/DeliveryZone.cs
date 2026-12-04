using MasterPOS.Domain.Common;

namespace MasterPOS.Domain.Web;

/// <summary>A staff-defined delivery area the public website offers at
/// checkout — "Inside ring road", "Bharatpur-10", "Airport side". One row per
/// zone, each carrying its own fee and minimum order.
///
/// It is a master (not config buried in Settings) because the website lists
/// zones as choices and staff edit them independently of any release. A zone
/// is soft-deactivatable rather than deleted: a customer's placed order keeps
/// its DeliveryZoneId, so removing a zone from the site must not orphan or
/// cascade away history.</summary>
public class DeliveryZone : CompanyOwnedEntity
{
    /// <summary>Shown to the customer as the choice label.</summary>
    public string Name { get; set; } = null!;

    /// <summary>Free-text coverage hint ("Bharatpur-10, near the bus park") so
    /// a customer can tell whether their address is served before ordering.</summary>
    public string? Area { get; set; }

    /// <summary>Flat delivery charge added to the bill as a Service line —
    /// money, never negative (see CK).</summary>
    public decimal Fee { get; set; }

    /// <summary>Minimum basket for the zone to be offered. Null = no minimum.
    /// Enforced at order time so a customer cannot check out below it.</summary>
    public decimal? MinOrder { get; set; }

    /// <summary>Hidden zones are simply not offered on the site; existing
    /// orders keep pointing at the row.</summary>
    public bool IsActive { get; set; } = true;

    /// <summary>Display order on the site (lowest first).</summary>
    public int SortOrder { get; set; }
}
