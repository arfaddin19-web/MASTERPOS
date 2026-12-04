using MasterPOS.Domain.Common;
using MasterPOS.Domain.Core;

namespace MasterPOS.Domain.Workforce;

/// <summary>
/// One employment contract / agreement for an employee — the "Contract &
/// Joining" record in the Employee → Contract → Joining flow. An employee can
/// hold only one *active* contract (no resignation, no end date passed); the
/// service enforces that on create/update. Resigning or setting an EndDate
/// closes the current contract so a new one can be opened.
/// </summary>
public class EmployeeContract : CompanyOwnedEntity
{
    public Guid EmployeeId { get; set; }
    public EmployeeContractType ContractType { get; set; }
    /// <summary>The designation/title stated in this contract, which may differ
    /// from the employee master's RoleTitle.</summary>
    public string? Designation { get; set; }
    public DateOnly StartDate { get; set; }
    /// <summary>Null = open-ended (Permanent). An EndDate in the past closes
    /// the contract automatically.</summary>
    public DateOnly? EndDate { get; set; }
    public DateOnly? ResignationDate { get; set; }
    public string? Notes { get; set; }

    public Employee Employee { get; set; } = null!;
}