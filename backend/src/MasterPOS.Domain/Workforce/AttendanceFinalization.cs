using MasterPOS.Domain.Common;

namespace MasterPOS.Domain.Workforce;

/// <summary>The authoritative "this employee-month's attendance is verified
/// and locked for payroll" marker. One row per (Employee, PeriodMonth, Year):
/// absent rows mean the month is still Open. Finalized locks editing; a
/// Reopened row is unlocked again for corrections, and every such reopen is
/// tracked (who, when, and the given reason) so payroll never silently
/// changes after it was calculated.</summary>
public class AttendanceFinalization : CompanyOwnedEntity
{
    public Guid EmployeeId { get; set; }

    public byte PeriodMonth { get; set; }

    public short PeriodYear { get; set; }

    public AttendanceFinalizationStatus Status { get; set; } = AttendanceFinalizationStatus.Finalized;

    public Guid? FinalizedByUserId { get; set; }

    public DateTime FinalizedAtUtc { get; set; }

    public Guid? ReopenedByUserId { get; set; }

    public DateTime? ReopenedAtUtc { get; set; }

    public string? ReopenReason { get; set; }

    public Employee Employee { get; set; } = null!;
}