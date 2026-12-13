using MasterPOS.Domain.Common;

namespace MasterPOS.Domain.Hotel;

/// <summary>Money received against a corporate (city-ledger) account — the
/// receipt side of the <see cref="FolioPayment"/>s booked with mode Company.
/// Outstanding(party) = Σ Company-mode payments − Σ receipts here.</summary>
public class CityLedgerReceipt : CompanyOwnedEntity
{
    public Guid PartyId { get; set; }

    public decimal Amount { get; set; }

    /// <summary>How the money actually arrived (Cash/Bank/…). Never Company —
    /// a receipt in Company mode would cancel itself out.</summary>
    public FolioPaymentMode PaymentMode { get; set; } = FolioPaymentMode.Cash;

    public string? Reference { get; set; }
    public string? Notes { get; set; }

    public DateTime ReceivedAtUtc { get; set; } = DateTime.UtcNow;
}
