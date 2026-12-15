using MasterPOS.Domain.Common;

namespace MasterPOS.Domain.Hotel;

/// <summary>The running bill of one stay (design recap — POS billing "Room" /
/// guest bill). One folio per <see cref="RoomStay"/>, opened on demand, holding
/// posted charges and payments. It stays Open until the balance is cleared and
/// the guest is checked out (Settle &amp; check out).</summary>
public class Folio : CompanyOwnedEntity
{
    public Guid? BranchId { get; set; }

    public Guid RoomStayId { get; set; }
    public Guid GuestId { get; set; }

    /// <summary>Snapshots so the bill prints correctly even if the guest or
    /// room is later renamed/reassigned.</summary>
    public string GuestName { get; set; } = null!;
    public string RoomNumber { get; set; } = "";

    public FolioStatus Status { get; set; } = FolioStatus.Open;

    /// <summary>Snapshot of the reservation advance already collected, shown on
    /// the bill as "Paid · advance" alongside subsequent payments.</summary>
    public decimal AdvanceAmount { get; set; }

    /// <summary>The shared group bill this folio belongs to, when the party
    /// settles several rooms as one account (master folio). Null = the normal
    /// standalone bill.</summary>
    public Guid? MasterFolioId { get; set; }

    public DateTime OpenedAtUtc { get; set; } = DateTime.UtcNow;
    public DateTime? SettledAtUtc { get; set; }
    public string? Notes { get; set; }

    public ICollection<FolioCharge> Charges { get; set; } = new List<FolioCharge>();
    public ICollection<FolioPayment> Payments { get; set; } = new List<FolioPayment>();
    public MasterFolio? MasterFolio { get; set; }
}

/// <summary>One posted charge on a folio.</summary>
public class FolioCharge : CompanyOwnedEntity
{
    public Guid FolioId { get; set; }
    public FolioChargeType ChargeType { get; set; } = FolioChargeType.Other;
    public string Description { get; set; } = "";
    public decimal Quantity { get; set; } = 1m;
    public decimal UnitPrice { get; set; }
    public decimal Amount { get; set; }

    /// <summary>For room nights, the night this charge covers — the night audit
    /// uses it to post each night exactly once.</summary>
    public DateOnly? BusinessDate { get; set; }

    /// <summary>The POS order transferred to this room, when the charge came
    /// from a restaurant/bar bill.</summary>
    public Guid? SourceOrderId { get; set; }

    /// <summary>The charge this row reverses. A void posts a matching NEGATIVE
    /// row instead of deleting the original, so the audit trail, the revenue
    /// reports and the printed bill keep both sides of the correction.</summary>
    public Guid? SourceChargeId { get; set; }

    public DateTime PostedAtUtc { get; set; } = DateTime.UtcNow;

    public Folio Folio { get; set; } = null!;
}

/// <summary>One payment tendered against a folio.</summary>
public class FolioPayment : CompanyOwnedEntity
{
    public Guid FolioId { get; set; }
    public FolioPaymentMode PaymentMode { get; set; } = FolioPaymentMode.Cash;
    public decimal Amount { get; set; }
    public string? Reference { get; set; }
    public DateTime ReceivedAtUtc { get; set; } = DateTime.UtcNow;
    public string? Notes { get; set; }

    /// <summary>The corporate account this payment is charged to — set (and
    /// required) only for <see cref="FolioPaymentMode.Company"/> payments;
    /// it is what the city ledger sums per party. Soft link on purpose: a
    /// party can be renamed without breaking the ledger, and the sum never
    /// depends on the party row still existing.</summary>
    public Guid? CompanyPartyId { get; set; }

    /// <summary>The payment this row refunds — a refund is a NEGATIVE payment
    /// against the same folio, linked to its original so a payment can only be
    /// refunded once.</summary>
    public Guid? RefundOfPaymentId { get; set; }

    public Folio Folio { get; set; } = null!;
}
