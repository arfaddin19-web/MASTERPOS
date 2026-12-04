namespace MasterPOS.Application.Sales;

public record DiscountOfferDto(
    Guid Id, string Name, string DiscountType, decimal Value,
    DateOnly? ValidFrom, DateOnly? ValidTo,
    TimeOnly? DailyStartTime, TimeOnly? DailyEndTime,
    bool ApplyToAllProducts,
    IReadOnlyList<Guid> ProductIds, IReadOnlyList<string> ProductNames,
    IReadOnlyList<Guid> ProductGroupIds, IReadOnlyList<string> ProductGroupNames,
    bool IsActive, string Availability);

public record UpsertDiscountOfferRequest(
    string Name, string DiscountType, decimal Value,
    DateOnly? ValidFrom = null, DateOnly? ValidTo = null,
    TimeOnly? DailyStartTime = null, TimeOnly? DailyEndTime = null,
    bool ApplyToAllProducts = true,
    IReadOnlyList<Guid>? ProductIds = null,
    IReadOnlyList<Guid>? ProductGroupIds = null);

public record SetDiscountOfferActiveRequest(bool IsActive);

public static class OfferAvailability
{
    public const string Active = "Active";
    public const string Upcoming = "Upcoming";
    public const string Closed = "Closed";
    public const string Expired = "Expired";
    public const string Inactive = "Inactive";
}