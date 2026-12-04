using MasterPOS.Domain.Common;

namespace MasterPOS.Domain.Hotel;

/// <summary>Currency list for the hotel module (design recap 3.3 / 3.7).
/// The base currency (normally NPR) has an exchange rate of 1 by definition.</summary>
public class Currency : CompanyOwnedEntity
{
    /// <summary>ISO 4217 three-letter code (NPR, USD, INR...).</summary>
    public string Code { get; set; } = null!;
    public string Name { get; set; } = null!;
    public string? Symbol { get; set; }
    public byte DecimalPlaces { get; set; } = 2;
    public bool IsBaseCurrency { get; set; }
    public bool IsActive { get; set; } = true;
}
