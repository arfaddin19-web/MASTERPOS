using MasterPOS.Domain.Common;
using MasterPOS.Domain.Core;

namespace MasterPOS.Domain.Workforce;

/// <summary>
/// One employee's bound salary component. The row's Value is the concrete
/// number applied to payroll: a fixed monthly amount when the component is a
/// fixed component, or a percent when the component is percent-based. Payroll
/// folds Earnings into AllowancesAmount and Deductions into DeductionsAmount
/// on every Monthly run line. Replacing an employee's rows *is* the salary
/// revision — Appraisal later writes a fresh set here.
/// </summary>
public class EmployeeSalaryStructure : CompanyOwnedEntity
{
    public Guid EmployeeId { get; set; }
    public Guid SalaryComponentId { get; set; }
    public decimal Value { get; set; }

    public Employee Employee { get; set; } = null!;
    public SalaryComponent SalaryComponent { get; set; } = null!;
}