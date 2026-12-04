using System.ComponentModel.DataAnnotations.Schema;
using MasterPOS.Domain.Common;
using MasterPOS.Domain.Core;

namespace MasterPOS.Domain.Workforce;

/// <summary>
/// A reusable named shift (e.g. "Morning 09–17", "Split 07–12 / 16–22").
/// Each shift is made of one or more ShiftSegments; a single-segment shift
/// behaves exactly like the original StartTime/EndTime model, while a split
/// shift sums its segments to get the day's standard hours. StartTime/EndTime
/// on this entity are kept as the display envelope — first segment start and
/// last segment end, what the Attendance tab shows as the shift window — but
/// attendance overtime is computed from StandardHours (the segment sum), never
/// from that envelope. The Employee master keeps a default ShiftStart/ShiftEnd
/// for employees without a roster, but the Shift → Roster → Attendance flow
/// overrides per-day via the Roster when one exists.
/// </summary>
public class ShiftDefinition : CompanyOwnedEntity
{
    public string Name { get; set; } = null!;
    public TimeOnly StartTime { get; set; }
    public TimeOnly EndTime { get; set; }
    public bool IsActive { get; set; } = true;

    /// <summary>The ordered working blocks of the shift. Blank for the
    /// pre-migration single-block model, so consumers always fall back to
    /// (StartTime, EndTime) whenever Segments is empty.</summary>
    public ICollection<ShiftSegment> Segments { get; set; } = new List<ShiftSegment>();

    /// <summary>Total paid working hours across all segments — what overtime
    /// is measured against. Falls back to the Start→End envelope for shifts
    /// saved before segmentation existed (no segment rows).</summary>
    [NotMapped]
    public decimal StandardHours
    {
        get
        {
            if (Segments.Count == 0)
            {
                var span = EndTime.ToTimeSpan() - StartTime.ToTimeSpan();
                return span.TotalHours > 0 ? Math.Round((decimal)span.TotalHours, 2) : 0m;
            }
            return Math.Round(Segments
                .Sum(s => Math.Max(0m, (decimal)(s.EndTime - s.StartTime).TotalHours)), 2);
        }
    }
}