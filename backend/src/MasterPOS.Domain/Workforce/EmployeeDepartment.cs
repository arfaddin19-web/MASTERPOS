using MasterPOS.Domain.Common;
using MasterPOS.Domain.Core;

namespace MasterPOS.Domain.Workforce;

/// <summary>
/// A company's HR department master (Kitchen, Service, Bar, Accounts…). An
/// employee may be assigned to exactly one department; the dropdown in the
/// employee form is fed from these rows and the inline "+" button adds one.
/// </summary>
public class EmployeeDepartment : CompanyOwnedEntity
{
    public string Name { get; set; } = null!;
    public bool IsActive { get; set; } = true;
}