using MasterPOS.Domain.Common;

namespace MasterPOS.Domain.Hotel;

/// <summary>One row per currency per date (design recap 3.7).
/// <see cref="AppliedRate"/> is the rate actually used on postings and is
/// stored on every posting so historical reports never change. The last known
/// rate carries forward when no row exists for the posting date.</summary>
public class ExchangeRate : CompanyOwnedEntity
{
    public Guid? BranchId { get; set; }
    public Guid CurrencyId { get; set; }

    public DateOnly RateDate { get; set; }

    /// <summary>Central-bank published rate: NPR for one unit of the currency.</summary>
    public decimal PublishedRate { get; set; }

    /// <summary>Percent BELOW the published rate (vendor-controlled), 0 = none.</summary>
    public decimal MarginPercent { get; set; }

    /// <summary>PublishedRate * (1 - MarginPercent/100). Computed, persisted.</summary>
    public decimal AppliedRate { get; set; }

    public string RateSource { get; set; } = "NRB";

    public Currency Currency { get; set; } = null!;
}
