using MasterPOS.Domain.Common;

namespace MasterPOS.Domain.Hotel;

/// <summary>Live state of a physical room (HMS Phase 2). Kept out of the Room
/// master on purpose (Room.cs notes status is tracked through check-in and
/// housekeeping). One row per room, created on demand; a missing row means
/// Vacant + Clean.</summary>
public class RoomStatus : CompanyOwnedEntity
{
    public Guid RoomId { get; set; }

    public RoomOccupancyStatus Occupancy { get; set; } = RoomOccupancyStatus.Vacant;
    public RoomHousekeepingStatus Housekeeping { get; set; } = RoomHousekeepingStatus.Clean;

    /// <summary>Set while the room is Occupied (the open RoomStay).</summary>
    public Guid? CurrentStayId { get; set; }

    public string? Notes { get; set; }
}
