namespace MasterPOS.Application.Masters;

public record PartyDto(
    Guid Id, string PartyType, string Name, string? Phone, string? Email, string? Address,
    string? VatOrPanNumber, decimal OpeningBalanceAmount, string OpeningBalanceType,
    decimal? CreditLimit, bool IsMember, string? Grade, decimal LoyaltyPoints, bool IsActive);

public record UpsertPartyRequest(
    string PartyType, string Name, string? Phone, string? Email, string? Address,
    string? VatOrPanNumber, decimal OpeningBalanceAmount, string OpeningBalanceType,
    decimal? CreditLimit, bool? IsMember, string? Grade);

public record SetPartyActiveRequest(bool IsActive);

public record SetPartyMemberRequest(bool IsMember, string? Grade = null);

/// <summary>Points scheme for the Members screen. EarnRates are "Rs spent
/// that earns 1 point"; RedeemRsPerPoint values are "Rs value of 1 point"
/// (a redeem only deducts points — the rate is the conversion shown to the
/// operator).</summary>
public record LoyaltySettingsDto(
    decimal SilverEarnRate, decimal GoldEarnRate, decimal PlatinumEarnRate,
    decimal SilverRedeemRsPerPoint, decimal GoldRedeemRsPerPoint, decimal PlatinumRedeemRsPerPoint);

public record UpdateLoyaltySettingsRequest(
    decimal SilverEarnRate, decimal GoldEarnRate, decimal PlatinumEarnRate,
    decimal SilverRedeemRsPerPoint, decimal GoldRedeemRsPerPoint, decimal PlatinumRedeemRsPerPoint);

/// <summary>Admin-triggered points redemption on the Members screen. Points
/// are deducted from the member's balance; no cash or party credit is ever
/// posted — the Rs value is informational only.</summary>
public record RedeemPartyPointsRequest(decimal Points);

public static class MemberGrades
{
    public const string Platinum = "Platinum";
    public const string Gold = "Gold";
    public const string Silver = "Silver";
    public static readonly string[] All = { Platinum, Gold, Silver };
}
