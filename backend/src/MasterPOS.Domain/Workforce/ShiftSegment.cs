namespace MasterPOS.Domain.Workforce;

/// <summary>
/// One contiguous working block inside a shift. A normal shift is a single
/// segment (09:00–17:00); a split shift is two or more (07:00–12:00,
/// 16:00–22:00) with a break in between. Standard working hours for the
/// whole shift are the union of segment durations — so overtime is measured
/// against the actual paid working time, not the envelope first-start →
/// last-end the Attendance tab displays.
/// </summary>
public class ShiftSegment
{
    public Guid Id { get; set; }

    /// <summary>Owning company (tenant key) — stamped by SaveChanges from the
    /// parent ShiftDefinition.</summary>
    public Guid CompanyId { get; set; }

    public Guid ShiftId { get; set; }
    /// <summary>1-based display order; sorted ascending.</summary>
    public int Sequence { get; set; }
    public TimeOnly StartTime { get; set; }
    public TimeOnly EndTime { get; set; }

    public ShiftDefinition Shift { get; set; } = null!;
}