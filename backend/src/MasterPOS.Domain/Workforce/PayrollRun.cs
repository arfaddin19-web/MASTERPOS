using MasterPOS.Domain.Common;
using MasterPOS.Domain.Core;

namespace MasterPOS.Domain.Workforce;

public class PayrollRun : CompanyOwnedEntity
{
    public Guid BranchId { get; set; }
    public byte PeriodMonth { get; set; }
    public short PeriodYear { get; set; }
    public PayrollRunType RunType { get; set; } = PayrollRunType.Monthly;
    public PayrollRunStatus Status { get; set; } = PayrollRunStatus.Draft;
    public DateTime? RunAtUtc { get; set; }
    public Guid? ReviewedByUserId { get; set; }
    public DateTime? ReviewedAtUtc { get; set; }
    public Guid? ApprovedByUserId { get; set; }
    public DateTime? ApprovedAtUtc { get; set; }
    public DateTime? PaidAtUtc { get; set; }
    /// <summary>How the net pay was disbursed once the run is paid — "Cash" or
    /// "Bank". The credited ledger account itself is captured by the payroll
    /// journal line, so reports (bank book, reconciliation) always show the
    /// real account; this is the summary on the run for the payroll list.</summary>
    public string? PaymentMode { get; set; }

    public Branch Branch { get; set; } = null!;
    public ICollection<PayrollRunLine> Lines { get; set; } = new List<PayrollRunLine>();
}
