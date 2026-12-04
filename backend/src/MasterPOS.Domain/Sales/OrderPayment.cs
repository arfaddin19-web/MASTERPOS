using MasterPOS.Domain.Common;
using MasterPOS.Domain.Workforce;

namespace MasterPOS.Domain.Sales;

/// <summary>
/// The Split Payment screen, one row per entry: any amount, any mode, an
/// optional label ("Guest 1"). Order.AmountPaid / Order.AmountRemaining
/// are just SUM(Amount) over these rows for one OrderId.
/// </summary>
public class OrderPayment : CompanyOwnedEntity
{
    public Guid OrderId { get; set; }
    public decimal Amount { get; set; }
    public PaymentMode PaymentMode { get; set; }
    public string? PaidByLabel { get; set; }
    public Guid CashierUserId { get; set; }
    public DateTime PaidAtUtc { get; set; } = DateTime.UtcNow;

    /// <summary>Bank the cheque draws on — required for Cheque/Pdc modes.</summary>
    public string? ChequeBankName { get; set; }
    /// <summary>The instrument number on the face of the cheque.</summary>
    public string? ChequeNumber { get; set; }
    /// <summary>Date written on the cheque. For Pdc this is typically in the
    /// future (when it can be deposited); for Cheque it is the presentation
    /// date.</summary>
    public DateOnly? ChequeDate { get; set; }

    /// <summary>The staff member whose tab this StaffCredit payment charges —
    /// required (and only meaningful) for PaymentMode.StaffCredit. On CloseBill
    /// the amount becomes a DuesType.StaffCredit row on that employee's ledger.</summary>
    public Guid? EmployeeId { get; set; }

    /// <summary>Null while this cheque still sits in Cheques in Hand; the UTC
    /// timestamp once it has been deposited (Dr Bank / Cr Cheques in Hand).</summary>
    public DateTime? DepositedAtUtc { get; set; }

    public Employee Employee { get; set; } = null!;

    public Order Order { get; set; } = null!;
}
