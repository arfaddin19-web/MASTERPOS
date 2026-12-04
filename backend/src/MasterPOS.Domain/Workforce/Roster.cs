using MasterPOS.Domain.Common;
using MasterPOS.Domain.Core;

namespace MasterPOS.Domain.Workforce;

/// <summary>
/// The daily assignment of an employee to a shift — one row per
/// (Employee, Day). Attendance picks the effective shift from here first and
/// falls back to the employee's own ShiftStart/ShiftEnd when no roster row
/// exists for the day.
/// </summary>
public class Roster : CompanyOwnedEntity
{
    public Guid EmployeeId { get; set; }
    public Guid ShiftId { get; set; }
    public DateOnly RosterDate { get; set; }

    public Employee Employee { get; set; } = null!;
    public ShiftDefinition Shift { get; set; } = null!;
}