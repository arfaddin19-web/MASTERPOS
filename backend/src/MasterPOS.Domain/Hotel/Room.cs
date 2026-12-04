using MasterPOS.Domain.Common;

namespace MasterPOS.Domain.Hotel;

/// <summary>Room master (design recap 3.2). Room status is NOT stored here —
/// it is tracked through check-in and housekeeping. Rate comes from the Rate
/// Plan through the room's type.</summary>
public class Room : CompanyOwnedEntity
{
    public Guid? BranchId { get; set; }

    /// <summary>Text so it can be "101", "A-101" or "Everest Suite".</summary>
    public string RoomNumber { get; set; } = null!;

    public Guid RoomTypeId { get; set; }
    public Guid? FloorBlockId { get; set; }
    public bool IsSmoking { get; set; }
    public string? Notes { get; set; }

    /// <summary>Inactive rooms leave booking but keep their history.</summary>
    public bool IsActive { get; set; } = true;

    public RoomType RoomType { get; set; } = null!;
    public FloorBlock? FloorBlock { get; set; }
}
