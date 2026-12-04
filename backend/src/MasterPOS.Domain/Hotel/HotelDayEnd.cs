using MasterPOS.Domain.Common;

namespace MasterPOS.Domain.Hotel;

/// <summary>One row per completed night-audit run (HMS Phase 2). The latest row
/// (by BusinessDate) is the hotel's current business date.</summary>
public class HotelDayEnd : CompanyOwnedEntity
{
    public Guid? BranchId { get; set; }

    /// <summary>The business date that was closed.</summary>
    public DateOnly BusinessDate { get; set; }
    public DateTime RunAtUtc { get; set; } = DateTime.UtcNow;
    public string? Notes { get; set; }
}
