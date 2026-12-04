using MasterPOS.Domain.Common;

namespace MasterPOS.Domain.Hotel;

/// <summary>A physical stay created when a guest checks in (HMS Phase 2). The
/// room board and in-house list read from here; check-out closes it. RoomId is
/// the assigned room, so one stay tracks one room at a time.</summary>
public class RoomStay : CompanyOwnedEntity
{
    public Guid? BranchId { get; set; }

    public Guid? ReservationId { get; set; }
    public Guid? ReservationRoomId { get; set; }

    public Guid RoomId { get; set; }
    public Guid GuestId { get; set; }
    public string GuestName { get; set; } = null!;

    public DateTime CheckInAtUtc { get; set; } = DateTime.UtcNow;
    public DateOnly ExpectedCheckOut { get; set; }
    public DateTime? CheckOutAtUtc { get; set; }

    /// <summary>Agreed nightly rate for this stay, resolved at check-in from
    /// the reservation room line (or entered for a walk-in). The night audit
    /// posts folio room charges from this.</summary>
    public decimal NightlyRate { get; set; }

    public RoomStayStatus Status { get; set; } = RoomStayStatus.InHouse;
}
