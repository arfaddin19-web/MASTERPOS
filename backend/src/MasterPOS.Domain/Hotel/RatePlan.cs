using MasterPOS.Domain.Common;

namespace MasterPOS.Domain.Hotel;

/// <summary>Rate Plan master (design recap 3.4). One plan covers all room types
/// through its <see cref="Rates"/> grid, priced in the guest category's
/// currency.</summary>
public class RatePlan : CompanyOwnedEntity
{
    public Guid? BranchId { get; set; }
    public string Name { get; set; } = null!;
    public MealPlan MealPlan { get; set; } = MealPlan.EP;
    public Guid GuestCategoryId { get; set; }

    public DateOnly? ValidFrom { get; set; }
    public DateOnly? ValidTo { get; set; }

    /// <summary>Bitmask of applicable weekdays; bit 0 = Sunday ... bit 6 =
    /// Saturday. 127 (all days) by default.</summary>
    public int ApplicableDaysMask { get; set; } = 127;

    public Guid? CancellationPolicyId { get; set; }

    /// <summary>Optional company/agent this is a contract rate for (free text).</summary>
    public string? CompanyName { get; set; }

    /// <summary>Resolution order when several plans match; lower wins.</summary>
    public int Priority { get; set; } = 100;

    /// <summary>Rates are quoted VAT-inclusive by default (recap 9).</summary>
    public bool TaxInclusive { get; set; } = true;

    /// <summary>The default plan per guest category, so a walk-in always
    /// finds a rate.</summary>
    public bool IsDefault { get; set; }

    public bool IsActive { get; set; } = true;

    public GuestCategory GuestCategory { get; set; } = null!;
    public CancellationPolicy? CancellationPolicy { get; set; }
    public ICollection<RatePlanRate> Rates { get; set; } = new List<RatePlanRate>();
}

/// <summary>One flat nightly rate for a room type within a rate plan.</summary>
public class RatePlanRate : CompanyOwnedEntity
{
    public Guid RatePlanId { get; set; }
    public Guid RoomTypeId { get; set; }
    public decimal NightlyRate { get; set; }

    public RatePlan RatePlan { get; set; } = null!;
    public RoomType RoomType { get; set; } = null!;
}
