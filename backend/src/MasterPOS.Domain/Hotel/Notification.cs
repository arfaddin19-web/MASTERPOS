using MasterPOS.Domain.Common;

namespace MasterPOS.Domain.Hotel;

/// <summary>One in-app notification event for the hotel's bell (review slice 6
/// — "Notifications + ops polish"). Events only: the actionable daily items
/// (arrivals due, overdue departures, night audit behind) are COMPUTED at read
/// time from live state, so they can never go stale — a row here is for
/// things that happened once (an online booking arriving).</summary>
public class HotelNotification : CompanyOwnedEntity
{
    /// <summary>Machine kind, e.g. "OnlineBooking".</summary>
    public string Kind { get; set; } = null!;

    public string Title { get; set; } = null!;
    public string? Body { get; set; }

    /// <summary>The record this points at (e.g. the reservation id) — lets the
    /// UI deep-link without guessing.</summary>
    public Guid? RelatedId { get; set; }

    public bool IsRead { get; set; }
}
