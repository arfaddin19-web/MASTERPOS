using MasterPOS.Domain.Common;

namespace MasterPOS.Domain.Web;

/// <summary>One online payment attempt (Fonepay PRN or eSewa booking) against a
/// web order.
///
/// Kept as its OWN table rather than columns on <see cref="WebOrder"/> for two
/// reasons: a customer whose first QR expired can try again, and each attempt
/// carries its own provider reference and status — collapsing them onto the
/// order would either lose the history or make "the" reference ambiguous.
///
/// The row is written BEFORE the provider call (status Initiated), so an
/// abandoned attempt is visible in the admin panel instead of vanishing, and
/// the provider's reference is queryable even if the response was lost.</summary>
public class PaymentAttempt : CompanyOwnedEntity
{
    /// <summary>The website order this attempt pays for.</summary>
    public Guid WebOrderId { get; set; }

    public WebPaymentMethod Method { get; set; }

    /// <summary>The provider's handle: Fonepay PRN or eSewa booking id.</summary>
    public string Reference { get; set; } = null!;

    /// <summary>eSewa's correlation id (status calls need both). Null for Fonepay.</summary>
    public string? CorrelationId { get; set; }

    /// <summary>The provider's QR payload — for eSewa the payment URL, for
    /// Fonepay the EMVCo QR string. Stored so every poll and every screen show
    /// the SAME code: asking the provider again would mint a fresh PRN/booking
    /// reference, and the customer would scan a handle nobody is checking.</summary>
    public string? QrPayload { get; set; }

    /// <summary>Amount the provider was asked for — snapshotted, so a later
    /// price change on the bill cannot rewrite what was actually requested.</summary>
    public decimal Amount { get; set; }

    public WebPaymentAttemptStatus Status { get; set; } = WebPaymentAttemptStatus.Initiated;

    /// <summary>When the provider confirmed it (null until Paid).</summary>
    public DateTime? PaidAtUtc { get; set; }

    /// <summary>Last provider detail we saw ("PENDING", "NOT_FOUND", an error …)
    /// — shown in the admin panel so a stuck attempt explains itself.</summary>
    public string? LastDetail { get; set; }

    public WebOrder Order { get; set; } = null!;
}
