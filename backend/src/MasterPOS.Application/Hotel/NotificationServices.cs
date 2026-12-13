using MasterPOS.Application.Common;
using MasterPOS.Domain.Common;
using MasterPOS.Domain.Hotel;
using MasterPOS.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace MasterPOS.Application.Hotel;

// HMS Notifications (section-3 slice 6) — the hotel bell's feed: computed
// daily ALERTS from live state (never stale, never stored) plus stored EVENT
// rows for things that happened once (an online booking arriving).

/// <summary>A computed, actionable daily item (arrivals due, overdue
/// departures, night audit behind). <c>Link</c> is a frontend route.</summary>
public record HotelNotificationAlertDto(string Kind, string Title, string Body, string? Link);

/// <summary>A stored one-off event.</summary>
public class HotelNotificationDto
{
    public Guid Id { get; set; }
    public string Kind { get; set; } = "";
    public string Title { get; set; } = "";
    public string? Body { get; set; }
    public Guid? RelatedId { get; set; }
    public bool IsRead { get; set; }
    public DateTime CreatedAtUtc { get; set; }
}

public class HotelNotificationFeedDto
{
    public IReadOnlyList<HotelNotificationAlertDto> Alerts { get; set; } = Array.Empty<HotelNotificationAlertDto>();
    public IReadOnlyList<HotelNotificationDto> Events { get; set; } = Array.Empty<HotelNotificationDto>();
}

public interface IHotelNotificationService
{
    /// <summary>The bell's payload: computed alerts + the latest events.</summary>
    Task<HotelNotificationFeedDto> GetFeedAsync(CancellationToken ct = default);

    /// <summary>Marks every unread event read (alerts are state — nothing to
    /// mark). Returns how many were flipped.</summary>
    Task<int> MarkAllReadAsync(CancellationToken ct = default);
}

public class HotelNotificationService : IHotelNotificationService
{
    private const int EventLimit = 20;

    private readonly MasterPosDbContext _db;
    private readonly ICurrentUserContext _currentUser;

    public HotelNotificationService(MasterPosDbContext db, ICurrentUserContext currentUser)
    {
        _db = db;
        _currentUser = currentUser;
    }

    public async Task<HotelNotificationFeedDto> GetFeedAsync(CancellationToken ct = default)
    {
        var companyId = _currentUser.CompanyId;
        var today = DateOnly.FromDateTime(DateTime.Today);

        // The SAME business-date rule the night audit uses: last closed day + 1
        // (or today when nothing was ever closed).
        var last = await _db.HotelDayEnds.AsNoTracking()
            .Where(d => d.CompanyId == companyId && !d.IsDeleted)
            .OrderByDescending(d => d.BusinessDate)
            .FirstOrDefaultAsync(ct);
        var businessDate = last == null ? today : last.BusinessDate.AddDays(1);

        var alerts = new List<HotelNotificationAlertDto>();

        // Arrivals due on the business date that have not checked in yet.
        var arrivals = await _db.Reservations.AsNoTracking().CountAsync(
            r => r.CompanyId == companyId && !r.IsDeleted
                && r.ArrivalDate == businessDate
                && (r.Status == ReservationStatus.Confirmed || r.Status == ReservationStatus.Tentative), ct);
        if (arrivals > 0)
            alerts.Add(new HotelNotificationAlertDto(
                "arrivals",
                $"{arrivals} arrival{(arrivals == 1 ? "" : "s")} due today",
                $"Guests arriving {businessDate:yyyy-MM-dd} have not checked in.",
                "/front-desk/check-in"));

        // In-house past their expected check-out.
        var overdue = await _db.RoomStays.AsNoTracking().CountAsync(
            st => st.CompanyId == companyId && !st.IsDeleted
                && st.Status == RoomStayStatus.InHouse
                && st.ExpectedCheckOut < businessDate, ct);
        if (overdue > 0)
            alerts.Add(new HotelNotificationAlertDto(
                "overdue",
                $"{overdue} departure{(overdue == 1 ? "" : "s")} overdue",
                "Past the expected check-out and still in-house.",
                "/front-desk/check-out"));

        // The business date is behind the calendar date: a day was skipped.
        if (businessDate < today)
            alerts.Add(new HotelNotificationAlertDto(
                "audit",
                "Night audit not closed",
                $"The business date is still {businessDate:yyyy-MM-dd} — close it before taking today's money.",
                "/front-desk/night-audit"));

        var events = await _db.Notifications.AsNoTracking()
            .Where(n => n.CompanyId == companyId && !n.IsDeleted)
            .OrderByDescending(n => n.CreatedAtUtc)
            .Take(EventLimit)
            .Select(n => new HotelNotificationDto
            {
                Id = n.Id,
                Kind = n.Kind,
                Title = n.Title,
                Body = n.Body,
                RelatedId = n.RelatedId,
                IsRead = n.IsRead,
                CreatedAtUtc = n.CreatedAtUtc,
            })
            .ToListAsync(ct);

        return new HotelNotificationFeedDto { Alerts = alerts, Events = events };
    }

    public async Task<int> MarkAllReadAsync(CancellationToken ct = default)
    {
        var unread = await _db.Notifications
            .Where(n => n.CompanyId == _currentUser.CompanyId && !n.IsDeleted && !n.IsRead)
            .ToListAsync(ct);
        if (unread.Count == 0) return 0;

        foreach (var n in unread) n.IsRead = true;
        await _db.SaveChangesAsync(ct);
        return unread.Count;
    }
}
