using MasterPOS.Domain.Common;

namespace MasterPOS.Domain.Hotel;

/// <summary>Reservation header (HMS Phase 2). One reservation covers one or
/// more rooms (see <see cref="ReservationRoom"/>). GuestName is snapshotted at
/// booking so the calendar/arrivals list never has to join the Guest master.</summary>
public class Reservation : CompanyOwnedEntity
{
    public Guid? BranchId { get; set; }

    /// <summary>Human-friendly booking reference, unique per company.</summary>
    public string ReservationNumber { get; set; } = null!;

    public Guid GuestId { get; set; }
    public string GuestName { get; set; } = null!;

    public Guid? GuestCategoryId { get; set; }
    public Guid? RatePlanId { get; set; }

    public DateOnly ArrivalDate { get; set; }
    public DateOnly DepartureDate { get; set; }
    public int Adults { get; set; } = 1;
    public int Children { get; set; }

    public ReservationSource Source { get; set; } = ReservationSource.WalkIn;
    public ReservationStatus Status { get; set; } = ReservationStatus.Confirmed;

    public string? CompanyOrAgent { get; set; }
    public decimal AdvanceAmount { get; set; }

    /// <summary>Fee charged because this booking was cancelled or never showed,
    /// priced from the rate plan's (falling back to the company default)
    /// cancellation policy at the moment the status flipped. 0 = free
    /// cancellation. Collected like any other money against the booking (see
    /// <see cref="ReservationPayment"/>); this is the amount owed, not the
    /// amount received.</summary>
    public decimal CancellationFeeAmount { get; set; }

    public Guid? CurrencyId { get; set; }
    public string? SpecialRequests { get; set; }
    public string? Notes { get; set; }

    public DateTime? HoldUntilUtc { get; set; }

    public ICollection<ReservationRoom> Rooms { get; set; } = new List<ReservationRoom>();
}

/// <summary>One room line on a reservation: the room type requested, the room
/// finally assigned (at check-in) and the agreed nightly rate.</summary>
public class ReservationRoom : CompanyOwnedEntity
{
    public Guid ReservationId { get; set; }
    public Guid RoomTypeId { get; set; }
    public Guid? RoomId { get; set; }
    public decimal NightlyRate { get; set; }

    public Reservation Reservation { get; set; } = null!;
    public RoomType RoomType { get; set; } = null!;
    public Room? Room { get; set; }
}
