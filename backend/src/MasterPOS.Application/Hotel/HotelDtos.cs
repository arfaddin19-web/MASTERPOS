namespace MasterPOS.Application.Hotel;

// ---------------------------------------------------------------------------
// Hotel / HMS Phase 1 master DTOs (design recap section 3).
// ---------------------------------------------------------------------------

public class CurrencyDto
{
    public Guid Id { get; set; }
    public string Code { get; set; } = null!;
    public string Name { get; set; } = null!;
    public string? Symbol { get; set; }
    public byte DecimalPlaces { get; set; }
    public bool IsBaseCurrency { get; set; }
    public bool IsActive { get; set; }
}

public class UpsertCurrencyRequest
{
    public string Code { get; set; } = null!;
    public string Name { get; set; } = null!;
    public string? Symbol { get; set; }
    public byte DecimalPlaces { get; set; } = 2;
    public bool IsBaseCurrency { get; set; }
    public bool IsActive { get; set; } = true;
}

public class ExchangeRateDto
{
    public Guid Id { get; set; }
    public Guid CurrencyId { get; set; }
    public string CurrencyCode { get; set; } = null!;
    public DateOnly RateDate { get; set; }
    public decimal PublishedRate { get; set; }
    public decimal MarginPercent { get; set; }
    public decimal AppliedRate { get; set; }
    public string RateSource { get; set; } = null!;
}

public class UpsertExchangeRateRequest
{
    public Guid CurrencyId { get; set; }
    public DateOnly RateDate { get; set; }
    public decimal PublishedRate { get; set; }
    public decimal MarginPercent { get; set; }
    public string RateSource { get; set; } = "NRB";
}

public class AmenityDto
{
    public Guid Id { get; set; }
    public string Name { get; set; } = null!;
    public bool IsActive { get; set; }
}

public class UpsertAmenityRequest
{
    public string Name { get; set; } = null!;
    public bool IsActive { get; set; } = true;
}

public class RoomTypeDto
{
    public Guid Id { get; set; }
    public string Name { get; set; } = null!;
    public string? ShortCode { get; set; }
    public string BedType { get; set; } = null!;
    public byte MaxAdults { get; set; }
    public byte MaxChildren { get; set; }
    public bool ExtraBedAllowed { get; set; }
    public string? Description { get; set; }
    public Guid? RevenueAccountId { get; set; }
    public bool IsActive { get; set; }
    public IReadOnlyList<Guid> AmenityIds { get; set; } = Array.Empty<Guid>();
}

public class UpsertRoomTypeRequest
{
    public string Name { get; set; } = null!;
    public string? ShortCode { get; set; }
    public string BedType { get; set; } = "Single";
    public byte MaxAdults { get; set; } = 1;
    public byte MaxChildren { get; set; }
    public bool ExtraBedAllowed { get; set; }
    public string? Description { get; set; }
    public Guid? RevenueAccountId { get; set; }
    public bool IsActive { get; set; } = true;
    public List<Guid> AmenityIds { get; set; } = new();
}

public class FloorBlockDto
{
    public Guid Id { get; set; }
    public string Name { get; set; } = null!;
    public bool IsActive { get; set; }
}

public class UpsertFloorBlockRequest
{
    public string Name { get; set; } = null!;
    public bool IsActive { get; set; } = true;
}

public class RoomDto
{
    public Guid Id { get; set; }
    public string RoomNumber { get; set; } = null!;
    public Guid RoomTypeId { get; set; }
    public string RoomTypeName { get; set; } = null!;
    public Guid? FloorBlockId { get; set; }
    public string? FloorBlockName { get; set; }
    public bool IsSmoking { get; set; }
    public string? Notes { get; set; }
    public bool IsActive { get; set; }
}

public class UpsertRoomRequest
{
    public string RoomNumber { get; set; } = null!;
    public Guid RoomTypeId { get; set; }
    public Guid? FloorBlockId { get; set; }
    public bool IsSmoking { get; set; }
    public string? Notes { get; set; }
    public bool IsActive { get; set; } = true;
}

public class GenerateRoomsRequest
{
    public int FromNumber { get; set; }
    public int ToNumber { get; set; }
    public Guid RoomTypeId { get; set; }
    public Guid? FloorBlockId { get; set; }
    public string? Prefix { get; set; }
}

public class GuestCategoryDto
{
    public Guid Id { get; set; }
    public string Name { get; set; } = null!;
    /// <summary>Preset code (DOMESTIC / SAARC / INTERNATIONAL) or null for a
    /// hand-made category.</summary>
    public string? Code { get; set; }
    public Guid CurrencyId { get; set; }
    public string CurrencyCode { get; set; } = null!;
    public bool IsActive { get; set; }
}

public class UpsertGuestCategoryRequest
{
    public string Name { get; set; } = null!;
    /// <summary>Optional preset code — normally left null; the presets
    /// endpoint stamps it for you.</summary>
    public string? Code { get; set; }
    public Guid CurrencyId { get; set; }
    public bool IsActive { get; set; } = true;
}

public class CancellationPolicyDto
{
    public Guid Id { get; set; }
    public string Name { get; set; } = null!;
    public string FreeCancelUnit { get; set; } = null!;
    public int FreeCancelValue { get; set; }
    public string LateChargeType { get; set; } = null!;
    public decimal? LateChargeValue { get; set; }
    public string NoShowChargeType { get; set; } = null!;
    public decimal? NoShowChargeValue { get; set; }
    public bool IsDefault { get; set; }
    public bool IsActive { get; set; }
}

public class UpsertCancellationPolicyRequest
{
    public string Name { get; set; } = null!;
    public string FreeCancelUnit { get; set; } = "Days";
    public int FreeCancelValue { get; set; }
    public string LateChargeType { get; set; } = "None";
    public decimal? LateChargeValue { get; set; }
    public string NoShowChargeType { get; set; } = "None";
    public decimal? NoShowChargeValue { get; set; }
    public bool IsDefault { get; set; }
    public bool IsActive { get; set; } = true;
}

public class RatePlanRateDto
{
    public Guid RoomTypeId { get; set; }
    public string RoomTypeName { get; set; } = null!;
    public decimal NightlyRate { get; set; }
}

public class RatePlanDto
{
    public Guid Id { get; set; }
    public string Name { get; set; } = null!;
    public string MealPlan { get; set; } = null!;
    public Guid GuestCategoryId { get; set; }
    public string GuestCategoryName { get; set; } = null!;
    public string GuestCategoryCurrencyCode { get; set; } = null!;
    public DateOnly? ValidFrom { get; set; }
    public DateOnly? ValidTo { get; set; }
    public int ApplicableDaysMask { get; set; }
    public Guid? CancellationPolicyId { get; set; }
    public string? CancellationPolicyName { get; set; }
    public string? CompanyName { get; set; }
    public int Priority { get; set; }
    public bool TaxInclusive { get; set; }
    public bool IsDefault { get; set; }
    public bool IsActive { get; set; }
    public IReadOnlyList<RatePlanRateDto> Rates { get; set; } = Array.Empty<RatePlanRateDto>();
}

public class UpsertRatePlanRequest
{
    public string Name { get; set; } = null!;
    public string MealPlan { get; set; } = "EP";
    public Guid GuestCategoryId { get; set; }
    public DateOnly? ValidFrom { get; set; }
    public DateOnly? ValidTo { get; set; }
    public int ApplicableDaysMask { get; set; } = 127;
    public Guid? CancellationPolicyId { get; set; }
    public string? CompanyName { get; set; }
    public int Priority { get; set; } = 100;
    public bool TaxInclusive { get; set; } = true;
    public bool IsDefault { get; set; }
    public bool IsActive { get; set; } = true;
    public List<RatePlanRateInput> Rates { get; set; } = new();
}

public class RatePlanRateInput
{
    public Guid RoomTypeId { get; set; }
    public decimal NightlyRate { get; set; }
}
