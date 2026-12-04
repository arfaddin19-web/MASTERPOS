using MasterPOS.Domain.Common;

namespace MasterPOS.Domain.Workforce;

public class PayrollRunLine
{
    public Guid Id { get; set; }

    /// <summary>Owning company (tenant key) — stamped by SaveChanges from the
    /// parent PayrollRun; payslip lines are read directly by reports.</summary>
    public Guid CompanyId { get; set; }

    public Guid PayrollRunId { get; set; }
    public Guid EmployeeId { get; set; }
    /// <summary>The employee's full monthly basic salary for the period —
    /// shown on the payslip as the "Basic Salary" earnings line, never
    /// pre-shrunk for absences. Unpaid days are instead a separate explicit
    /// LossOfPayAmount deduction below it, so Basic always reads as the
    /// employee's real basic.</summary>
    public decimal BasicAmount { get; set; }
    /// <summary>Unpaid days (marked Absent + days with no record at all) × the
    /// daily rate (Basic ÷ calendar days in the period) — the explicit
    /// "Loss of Pay" deduction that turns full Basic into what the worked days
    /// actually earned. Zero for un-finalized (AttendancePending) lines.</summary>
    public decimal LossOfPayAmount { get; set; }
    /// <summary>Late arrivals that exceeded the company's grace minutes,
    /// deducted minute-by-minute at the monthly-salary-per-minute rate
    /// (daily rate ÷ standard hours ÷ 60). Requires a recorded check-in time
    /// and the employee's shift start; a Late mark without a time is paid as
    /// attended with no minute deduction.</summary>
    public decimal LateDeductionAmount { get; set; }
    public decimal AllowancesAmount { get; set; }
    public decimal OvertimeAmount { get; set; }
    public decimal DeductionsAmount { get; set; }
    public decimal AdvanceDeductionAmount { get; set; }
    /// <summary>Portion of the recovered dues that came from the employee's
    /// StaffCredit dining tab (recovered into Staff Credit Receivable) — the
    /// AdvanceDeductionAmount covers cash advances; together they reduce the
    /// employee's total due balance at complete time.</summary>
    public decimal StaffCreditDeductionAmount { get; set; }
    /// <summary>Employee-side contribution — reduces NetPayAmount.</summary>
    public decimal PfEmployeeAmount { get; set; }
    /// <summary>Employer-side contribution — informational only, never
    /// subtracted from the employee's own pay.</summary>
    public decimal PfEmployerAmount { get; set; }
    public decimal SsfEmployeeAmount { get; set; }
    public decimal SsfEmployerAmount { get; set; }
    /// <summary>Withheld income tax, from the company's TaxSlabs table —
    /// zero whenever PayrollSettings.TdsEnabled is off.</summary>
    public decimal TdsAmount { get; set; }
    public decimal NetPayAmount { get; set; }
    /// <summary>Attendance snapshot at compute time — the day counts behind
    /// BasicAmount: marked working days (Present/Late/OnLeave), marked Absent
    /// days, and the calendar days in the period. Frozen with the line so the
    /// displayed attendance always matches the amounts even if the attendance
    /// ledger changes later.</summary>
    public int PaidDays { get; set; }
    public int AbsentDays { get; set; }
    public int TotalDays { get; set; }
    public PayrollLineStatus LineStatus { get; set; } = PayrollLineStatus.Ready;

    public PayrollRun PayrollRun { get; set; } = null!;
    public Employee Employee { get; set; } = null!;
}
