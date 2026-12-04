using MasterPOS.Domain.Common;
using MasterPOS.Domain.Core;
using MasterPOS.Domain.Masters;

namespace MasterPOS.Domain.Accounting;

/// <summary>
/// The "Payment Entry" transaction — settling a party's outstanding
/// balance, independent of a specific POS order (that's Sales.OrderPayment
/// instead). ReferenceType/ReferenceId optionally ties a payment to the
/// invoice it's settling.
/// </summary>
public class PartyPayment : CompanyOwnedEntity
{
    public Guid BranchId { get; set; }
    public Guid PartyId { get; set; }
    public PartyPaymentDirection Direction { get; set; }
    public decimal Amount { get; set; }
    public PaymentMode PaymentMode { get; set; }
    /// <summary>The vouched number this entry carries in the register — 'PV-…'
    /// for paid-out entries, 'RV-…' for received-in ones. Issued like a
    /// journal number so it is human-reviewable on the voucher print.</summary>
    public string VoucherNumber { get; set; } = string.Empty;
    public PartyPaymentReferenceType? ReferenceType { get; set; }
    public Guid? ReferenceId { get; set; }
    public DateOnly PaymentDate { get; set; }
    public string? Narration { get; set; }

    /// <summary>Bank the cheque draws on — required for Cheque/Pdc modes.</summary>
    public string? ChequeBankName { get; set; }
    /// <summary>The instrument number on the face of the cheque.</summary>
    public string? ChequeNumber { get; set; }
    /// <summary>Date written on the cheque. For Pdc this is typically in the
    /// future (when it can be deposited); for Cheque it is the presentation
    /// date.</summary>
    public DateOnly? ChequeDate { get; set; }

    /// <summary>Null while this cheque still sits in Cheques in Hand; the UTC
    /// timestamp once it has been deposited (Dr Bank / Cr Cheques in Hand).</summary>
    public DateTime? DepositedAtUtc { get; set; }

    /// <summary>Only ever set on a paid-out (issued) cheque: null while the
    /// cheque still sits in the "Cheques Issued" liability; the UTC timestamp
    /// once the bank has honoured it (Dr Cheques Issued / Cr Bank).</summary>
    public DateTime? ClearedAtUtc { get; set; }

    /// <summary>When a recorded payment is corrected through Edit, this points
    /// at the reversal entry (opposite direction) that nets the ledger back to
    /// zero so the original never disappears from the register.</summary>
    public Guid? ReversedByPaymentId { get; set; }

    public Branch Branch { get; set; } = null!;
    public Party Party { get; set; } = null!;
}
