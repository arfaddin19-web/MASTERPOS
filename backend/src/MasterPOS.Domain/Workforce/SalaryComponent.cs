using MasterPOS.Domain.Common;
using MasterPOS.Domain.Core;

namespace MasterPOS.Domain.Workforce;

/// <summary>
/// A named salary-structure component (master row): an Earning (House Rent,
/// Dearness, Transport…) or a Deduction (Professional Tax, Staff Welfare…).
/// The value is either a fixed monthly amount (IsPercent = false) or a
/// percent of the employee's BasicSalary (IsPercent = true). EmployeeSalaryStructure
/// rows bind an employee to a component with a concrete Value.
/// </summary>
public class SalaryComponent : CompanyOwnedEntity
{
    public string Name { get; set; } = null!;
    public SalaryComponentType ComponentType { get; set; }
    /// <summary>false = Value is a fixed monthly amount; true = Value is a
    /// percent of the employee's BasicSalary.</summary>
    public bool IsPercent { get; set; }
    public decimal Value { get; set; }
    public bool IsActive { get; set; } = true;
}