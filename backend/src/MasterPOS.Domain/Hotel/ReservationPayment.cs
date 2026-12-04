using MasterPOS.Domain.Common;

namespace MasterPOS.Domain.Hotel;

/// <summary>One advance/deposit taken against a booking (design recap — money
/// collected BEFORE the guest arrives).
///
/// <see cref="Reservation.AdvanceAmount"/> is the running total of what has
/// actually been collected (it is what check-out maths and the folio's
/// "Paid · advance" snapshot read); this table is the tender-by-tender record
/// behind that total — when it was taken, how, and under what reference — so an
/// advance can be shown, audited and refunded instead of being a typed number
/// nobody ever received.</summary>
public class ReservationPayment : CompanyOwnedEntity
{
    public Guid ReservationId { get; set; }

    public FolioPaymentMode PaymentMode { get; set; } = FolioPaymentMode.Cash;

    public decimal Amount { get; set; }

    /// <summary>Bank/transaction reference for non-cash tenders.</summary>
    public string? Reference { get; set; }

    public string? Notes { get; set; }

    public DateTime ReceivedAtUtc { get; set; } = DateTime.UtcNow;

    public Reservation Reservation { get; set; } = null!;
}
