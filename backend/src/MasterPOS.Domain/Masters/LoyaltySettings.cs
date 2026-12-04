using MasterPOS.Domain.Common;

namespace MasterPOS.Domain.Masters;

/// <summary>
/// One row per Company — the points scheme for the Members screen. Earning
/// is "Rs spent that earns 1 point" per grade (read at bill-close time by
/// OrderService); redemption is "Rs value of 1 point" per grade (used by the
/// Members redeem dialog purely as a points→Rs conversion, since a redeem
/// only deducts points — it never posts cash or party credit). All rates are
/// company-wide, stored server-side so every POS device and the Members
/// screen agree. A missing row means the company still runs the built-in
/// defaults (see the property initializers); OrderService and the Members
/// screen both fall back to those when no row exists yet.
/// </summary>
public class LoyaltySettings : CompanyOwnedEntity
{
    public const string Platinum = "Platinum";
    public const string Gold = "Gold";
    public const string Silver = "Silver";

    // ---- Earning: Rs spent that earns 1 point ----
    public decimal SilverEarnRate { get; set; } = 300m;
    public decimal GoldEarnRate { get; set; } = 250m;
    public decimal PlatinumEarnRate { get; set; } = 200m;

    // ---- Redemption: Rs value of 1 point ----
    public decimal SilverRedeemRsPerPoint { get; set; } = 1m;
    public decimal GoldRedeemRsPerPoint { get; set; } = 1m;
    public decimal PlatinumRedeemRsPerPoint { get; set; } = 1m;

    public decimal EarnRateFor(string? grade) => grade switch
    {
        Platinum => PlatinumEarnRate,
        Gold => GoldEarnRate,
        Silver => SilverEarnRate,
        _ => 0m,
    };

    public decimal RedeemRsForPoint(string? grade) => grade switch
    {
        Platinum => PlatinumRedeemRsPerPoint,
        Gold => GoldRedeemRsPerPoint,
        Silver => SilverRedeemRsPerPoint,
        _ => 0m,
    };
}