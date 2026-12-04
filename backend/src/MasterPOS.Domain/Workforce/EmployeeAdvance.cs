using MasterPOS.Domain.Common;

namespace MasterPOS.Domain.Workforce;

/// <summary>
/// The employee's debt ledger row. Two kinds share the table:
/// <see cref="DuesType.Advance"/> — cash drawn before payday; and
/// <see cref="DuesType.StaffCredit"/> — a meal put on the employee's tab via
/// the StaffCredit POS payment mode, carrying the OrderId that raised it.
/// Both recover the same way (FIFO from payroll / manual recovery), so
/// Advances, the credit tab and the payroll deduction all talk one ledger.
/// </summary>
public class EmployeeAdvance : CompanyOwnedEntity
{
    public Guid EmployeeId { get; set; }
    public DuesType DuesType { get; set; } = DuesType.Advance;
    /// <summary>The StaffCredit order this due came from — null for a cash advance.</summary>
    public Guid? OrderId { get; set; }
    public decimal Amount { get; set; }
    public DateOnly AdvanceDate { get; set; }
    public string? Reason { get; set; }
    /// <summary>What the money was handed over as — Cash, Bank, Cheque,
    /// Fonepay, eSewa, Khalti, … The disbursement posts this amount to that
    /// mode's account (Cr Cash/Bank/Cheques Issued).</summary>
    public string? PaymentMode { get; set; }
    public decimal AmountRecovered { get; set; }
    public AdvanceStatus Status { get; set; } = AdvanceStatus.Open;

    public Employee Employee { get; set; } = null!;
    /// <summary>Every manual recovery on this advance, one row per recovery,
    /// each with the channel the money came back through.</summary>
    public ICollection<EmployeeAdvanceRecovery> Recoveries { get; set; } = new List<EmployeeAdvanceRecovery>();
}