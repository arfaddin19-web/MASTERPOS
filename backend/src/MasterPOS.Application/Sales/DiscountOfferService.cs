using MasterPOS.Application.Common;
using MasterPOS.Domain.Common;
using MasterPOS.Domain.Masters;
using MasterPOS.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace MasterPOS.Application.Sales;

public class DiscountOfferService : IDiscountOfferService
{
    private readonly MasterPosDbContext _db;
    private readonly ICurrentUserContext _currentUser;

    public DiscountOfferService(MasterPosDbContext db, ICurrentUserContext currentUser)
    {
        _db = db;
        _currentUser = currentUser;
    }

    public async Task<DiscountOfferDto> CreateAsync(UpsertDiscountOfferRequest request, CancellationToken ct = default)
    {
        Validate(request);
        var offer = new DiscountOffer
        {
            CompanyId = _currentUser.CompanyId,
            Name = request.Name,
            DiscountType = Enum.Parse<DiscountType>(request.DiscountType, ignoreCase: true),
            Value = request.Value,
            ValidFrom = request.ValidFrom,
            ValidTo = request.ValidTo,
            DailyStartTime = request.DailyStartTime,
            DailyEndTime = request.DailyEndTime,
            ApplyToAllProducts = request.ApplyToAllProducts,
        };
        _db.DiscountOffers.Add(offer);
        await _db.SaveChangesAsync(ct);
        AddScopeLinks(offer, request);
        await _db.SaveChangesAsync(ct);
        return ToDto(await GetOwnedWithLinksAsync(offer.Id, ct));
    }

    public async Task<DiscountOfferDto> UpdateAsync(Guid id, UpsertDiscountOfferRequest request, CancellationToken ct = default)
    {
        Validate(request);
        var offer = await GetOwnedWithLinksAsync(id, ct);

        offer.Name = request.Name;
        offer.DiscountType = Enum.Parse<DiscountType>(request.DiscountType, ignoreCase: true);
        offer.Value = request.Value;
        offer.ValidFrom = request.ValidFrom;
        offer.ValidTo = request.ValidTo;
        offer.DailyStartTime = request.DailyStartTime;
        offer.DailyEndTime = request.DailyEndTime;
        offer.ApplyToAllProducts = request.ApplyToAllProducts;

        // Re-snapshot the scope: drop the old links, keep only what was picked.
        _db.OfferProducts.RemoveRange(offer.Products);
        _db.OfferProductGroups.RemoveRange(offer.ProductGroups);
        offer.Products.Clear();
        offer.ProductGroups.Clear();
        await _db.SaveChangesAsync(ct);

        AddScopeLinks(offer, request);
        await _db.SaveChangesAsync(ct);
        return ToDto(await GetOwnedWithLinksAsync(offer.Id, ct));
    }

    public async Task<DiscountOfferDto> SetActiveAsync(Guid id, SetDiscountOfferActiveRequest request, CancellationToken ct = default)
    {
        var offer = await GetOwnedWithLinksAsync(id, ct);
        offer.IsActive = request.IsActive;
        await _db.SaveChangesAsync(ct);
        return ToDto(offer);
    }

    public async Task DeleteAsync(Guid id, CancellationToken ct = default)
    {
        var offer = await GetOwnedAsync(id, ct);
        offer.IsDeleted = true;
        await _db.SaveChangesAsync(ct);
    }

    public async Task<IReadOnlyList<DiscountOfferDto>> ListAsync(bool activeOnly = false, CancellationToken ct = default)
    {
        var query = _db.DiscountOffers.Where(o => o.CompanyId == _currentUser.CompanyId && !o.IsDeleted);
        if (activeOnly) query = query.Where(o => o.IsActive);

        var offers = await query
            .Include(o => o.Products).ThenInclude(x => x.Product)
            .Include(o => o.ProductGroups).ThenInclude(x => x.ProductGroup)
            .OrderBy(o => o.Name)
            .ToListAsync(ct);
        return offers.Select(ToDto).ToList();
    }

    private void AddScopeLinks(DiscountOffer offer, UpsertDiscountOfferRequest request)
    {
        if (offer.ApplyToAllProducts)
        {
            offer.Products.Clear();
            offer.ProductGroups.Clear();
            return;
        }

        foreach (var productId in (request.ProductIds ?? Array.Empty<Guid>()).Distinct())
            offer.Products.Add(new OfferProduct { OfferId = offer.Id, ProductId = productId });
        foreach (var groupId in (request.ProductGroupIds ?? Array.Empty<Guid>()).Distinct())
            offer.ProductGroups.Add(new OfferProductGroup { OfferId = offer.Id, ProductGroupId = groupId });
    }

    private static (DiscountType Type, decimal Value) Validate(UpsertDiscountOfferRequest request)
    {
        if (string.IsNullOrWhiteSpace(request.Name))
            throw new AppException("Name is required.");
        if (!Enum.TryParse<DiscountType>(request.DiscountType, ignoreCase: true, out var type))
            throw new AppException($"Unknown discount type '{request.DiscountType}'.");
        if (request.Value <= 0)
            throw new AppException("Value must be greater than zero.");
        if (type == DiscountType.Percent && request.Value > 100)
            throw new AppException("A Percent discount can't exceed 100.");
        if (request.ValidFrom is { } from && request.ValidTo is { } to && to < from)
            throw new AppException("Valid To can't be before Valid From.");

        if (request.DailyStartTime is { } start && request.DailyEndTime is { } end)
        {
            if (end <= start)
                throw new AppException("Offer end time must be after the start time.");
        }
        else if (request.DailyStartTime is not null || request.DailyEndTime is not null)
        {
            throw new AppException("Set both a start and end time for a limited-hours offer.");
        }

        if (!request.ApplyToAllProducts && (request.ProductIds == null || request.ProductIds.Count == 0) && (request.ProductGroupIds == null || request.ProductGroupIds.Count == 0))
            throw new AppException("Select at least one product or group, or choose 'All Products'.");

        return (type, request.Value);
    }

    private async Task<DiscountOffer> GetOwnedAsync(Guid id, CancellationToken ct)
    {
        var offer = await _db.DiscountOffers.SingleOrDefaultAsync(
            o => o.Id == id && o.CompanyId == _currentUser.CompanyId && !o.IsDeleted, ct);
        return offer ?? throw new AppException("Discount offer not found.");
    }

    private async Task<DiscountOffer> GetOwnedWithLinksAsync(Guid id, CancellationToken ct)
        => await _db.DiscountOffers
            .Include(o => o.Products).ThenInclude(x => x.Product)
            .Include(o => o.ProductGroups).ThenInclude(x => x.ProductGroup)
            .SingleOrDefaultAsync(o => o.Id == id && o.CompanyId == _currentUser.CompanyId && !o.IsDeleted, ct)
            ?? throw new AppException("Discount offer not found.");

    private static DiscountOfferDto ToDto(DiscountOffer o) => new(
        o.Id, o.Name, o.DiscountType.ToString(), o.Value,
        o.ValidFrom, o.ValidTo,
        o.DailyStartTime, o.DailyEndTime,
        o.ApplyToAllProducts,
        o.Products.Select(x => x.ProductId).ToList(),
        o.Products.Select(x => x.Product.Name).ToList(),
        o.ProductGroups.Select(x => x.ProductGroupId).ToList(),
        o.ProductGroups.Select(x => x.ProductGroup.Name).ToList(),
        o.IsActive,
        Availability(o));

    /// <summary>What the offer means "right now": Active, Upcoming (date or
    /// daily window hasn't started), Closed (window has ended for today),
    /// Expired (validity dates over) or Inactive.</summary>
    private static string Availability(DiscountOffer o)
    {
        if (!o.IsActive) return OfferAvailability.Inactive;

        var now = DateTime.Now;
        var today = DateOnly.FromDateTime(now);
        if (o.ValidTo is { } to && to < today) return OfferAvailability.Expired;
        if (o.ValidFrom is { } from && from > today) return OfferAvailability.Upcoming;

        if (o.DailyStartTime is { } start && o.DailyEndTime is { } end)
        {
            var time = TimeOnly.FromDateTime(now);
            if (time < start) return OfferAvailability.Upcoming;
            if (time >= end) return OfferAvailability.Closed;
        }
        return OfferAvailability.Active;
    }
}