using MasterPOS.Domain.Common;
using MasterPOS.Domain.Sales;

namespace MasterPOS.Domain.Web;

/// <summary>The website's side of one online order: everything the public
/// flow needs that a counter bill does not.
///
/// Deliberately a SIDE TABLE keyed to <see cref="Order"/>, not extra columns
/// on it. <c>OrderStatus</c> is a PAYMENT lifecycle (Open → Paid) that the POS
/// derives from tendering; delivery tracking is a FULFILMENT lifecycle that
/// moves independently — an order can be fully Paid while still Preparing.
/// Folding tracking into Order would force every POS code path that switches
/// on Status to reason about a state it never sets. A side table keeps the
/// POS untouched: the bill still appears in the existing Delivery strip as an
/// ordinary Order, and only the website/ops screens read this row.</summary>
public class WebOrder : CompanyOwnedEntity
{
    /// <summary>The MPOS bill this order raised. Ordinary in every respect —
    /// lines, stock deduction, KOT and the sales journal all flow through the
    /// existing Order pipeline.</summary>
    public Guid OrderId { get; set; }

    /// <summary>Null for guest checkout (no account needed to order).</summary>
    public Guid? WebCustomerId { get; set; }

    public Guid? DeliveryZoneId { get; set; }

    /// <summary>Snapshot at order time: zones can be renamed or retired and
    /// the bill must still show where it was going.</summary>
    public string DeliveryAddress { get; set; } = null!;

    /// <summary>The rider calls this number. Snapshotted, not a Party.Phone
    /// lookup — the phone given at checkout is the one to call.</summary>
    public string Phone { get; set; } = null!;

    /// <summary>Unguessable public lookup key (22 base62 chars) for the
    /// tracking page. Only this is ever exposed anonymously: an OrderId is a
    /// sequential-ish GUID the customer has no business guessing, and the
    /// tracking endpoint must never become an order oracle.</summary>
    public string TrackingCode { get; set; } = null!;

    public WebFulfilmentStatus FulfilmentStatus { get; set; } = WebFulfilmentStatus.Received;

    public WebPaymentStatus PaymentStatus { get; set; } = WebPaymentStatus.Pending;

    /// <summary>The method chosen at checkout: Cash (on delivery/handover — no
    /// money moves online) or an online provider. Null only for rows written
    /// before this column existed.</summary>
    public WebPaymentMethod? PaymentMethod { get; set; }

    /// <summary>The delivery charge that went on the bill (0 for pickup).
    /// Snapshotted so the tracker and the admin panel can show the fee without
    /// re-deriving it from the line, which may since have been edited at the
    /// counter.</summary>
    public decimal? DeliveryFee { get; set; }

    /// <summary>Fonepay's payment request number — the handle used to poll
    /// for settlement. Null when the customer chose cash on delivery.</summary>
    public string? FonepayPrn { get; set; }

    /// <summary>Customer's instruction to the kitchen ("no chilli", "extra
    /// napkins"). Kept off Order.Note so the counter view is not polluted by
    /// web-only detail.</summary>
    public string? CustomerNote { get; set; }

    /// <summary>Staff's note on the last fulfilment change ("rider stuck at
    /// gate", "customer asked to come at 7"). Audit for the ops board.</summary>
    public string? FulfilmentNote { get; set; }

    public DateTime PlacedAtUtc { get; set; } = DateTime.UtcNow;

    /// <summary>When the fulfilment status last moved — drives "12 min ago"
    /// on the ops board and the staleness of a stuck order.</summary>
    public DateTime? StatusChangedAtUtc { get; set; }

    public DateTime? PaidAtUtc { get; set; }

    public Order Order { get; set; } = null!;
    public WebCustomer? Customer { get; set; }
    public DeliveryZone? DeliveryZone { get; set; }
}
