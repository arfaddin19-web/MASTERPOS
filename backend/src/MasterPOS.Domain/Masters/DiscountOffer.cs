using MasterPOS.Domain.Common;

namespace MasterPOS.Domain.Masters;

/// <summary>
/// A discount offer (percent or flat amount) with an optional date validity
/// window, an optional daily time window (e.g. Happy Hour 3pm–5pm) and an
/// optional product scope — either applies to all products, or only to the
/// linked products (Items) and product groups (Groups). Scope is maintained
/// through the OfferProduct / OfferProductGroup join entities.
/// </summary>
public class DiscountOffer : CompanyOwnedEntity
{
    public string Name { get; set; } = null!;
    public DiscountType DiscountType { get; set; }
    public decimal Value { get; set; }
    public DateOnly? ValidFrom { get; set; }
    public DateOnly? ValidTo { get; set; }
    /// <summary>Daily window start (e.g. 15:00 for a 3pm start). Null = all day.</summary>
    public TimeOnly? DailyStartTime { get; set; }
    /// <summary>Daily window end (e.g. 17:00 for a 5pm end). Null = all day.</summary>
    public TimeOnly? DailyEndTime { get; set; }
    /// <summary>true = applies to every product; false = only OfferProducts/OfferProductGroups.</summary>
    public bool ApplyToAllProducts { get; set; } = true;
    public bool IsActive { get; set; } = true;

    public ICollection<OfferProduct> Products { get; set; } = new List<OfferProduct>();
    public ICollection<OfferProductGroup> ProductGroups { get; set; } = new List<OfferProductGroup>();
}

/// <summary>Join between an offer and a specifically selected product (an "item").</summary>
public class OfferProduct : CompanyOwnedEntity
{
    public Guid OfferId { get; set; }
    public Guid ProductId { get; set; }
    public DiscountOffer Offer { get; set; } = null!;
    public Product Product { get; set; } = null!;
}

/// <summary>Join between an offer and a product group — every product in the group is included.</summary>
public class OfferProductGroup : CompanyOwnedEntity
{
    public Guid OfferId { get; set; }
    public Guid ProductGroupId { get; set; }
    public DiscountOffer Offer { get; set; } = null!;
    public ProductGroup ProductGroup { get; set; } = null!;
}