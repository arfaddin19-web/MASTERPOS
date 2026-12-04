using MasterPOS.Domain.Common;

namespace MasterPOS.Domain.Workforce;

/// <summary>
/// One manual recovery on an <see cref="EmployeeAdvance"/> — the amount, the
/// date it was collected and the channel it came back in (Cash, Bank, Cheque,
/// Fonepay, eSewa, Khalti, …). Each recovery also posts its own journal entry
/// (Dr Cash·Bank·Cheques in Hand / Cr Employee Advances), so the ledger always
/// reflects exactly what came back and when. Payroll deductions recover
/// advances too, but those never create a recovery row (money never leaves the
/// settle — it is withheld and lands in the same payroll posting instead).
/// </summary>
public class EmployeeAdvanceRecovery : CompanyOwnedEntity
{
    public Guid AdvanceId { get; set; }
    public decimal Amount { get; set; }
    public DateOnly RecoveryDate { get; set; }
    public string? PaymentMode { get; set; }

    public EmployeeAdvance Advance { get; set; } = null!;
}