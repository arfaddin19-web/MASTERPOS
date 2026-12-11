using MasterPOS.Application.Common;
using MasterPOS.Application.Sales;
using MasterPOS.Domain.Common;
using MasterPOS.Domain.Web;
using MasterPOS.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace MasterPOS.Application.Web;

/// <summary>The website's ADMIN side: the delivery areas the checkout offers,
/// and the web orders staff run the kitchen from. Authenticated (unlike
/// <c>/api/web</c>), so it reads the company from <see cref="ICurrentUserContext"/>
/// like every other service.</summary>
public interface IWebsiteAdminService
{
    Task<IReadOnlyList<DeliveryZoneDto>> ListZonesAsync(CancellationToken ct = default);
    Task<DeliveryZoneDto> CreateZoneAsync(DeliveryZoneUpsertRequest request, CancellationToken ct = default);
    Task<DeliveryZoneDto> UpdateZoneAsync(Guid id, DeliveryZoneUpsertRequest request, CancellationToken ct = default);
    Task DeleteZoneAsync(Guid id, CancellationToken ct = default);

    Task<IReadOnlyList<WebOrderAdminDto>> ListOrdersAsync(CancellationToken ct = default);
    Task UpdateFulfilmentAsync(Guid webOrderId, UpdateFulfilmentRequest request, CancellationToken ct = default);

    /// <summary>Takes the money back off a paid web order: every payment on the
    /// bill is removed through the ordinary service (so Day End, the journal
    /// and the reports see the reversal) and the web row becomes Refunded.</summary>
    Task RefundPaymentAsync(Guid webOrderId, CancellationToken ct = default);
}

public sealed class WebsiteAdminService : IWebsiteAdminService
{
    private const int MaxNameLength = 120;
    private const int MaxAreaLength = 300;
    private const int MaxNoteLength = 300;
    private const int OrderListLimit = 200;

    private readonly MasterPosDbContext _db;
    private readonly ICurrentUserContext _currentUser;
    private readonly IOrderService _orders;

    public WebsiteAdminService(MasterPosDbContext db, ICurrentUserContext currentUser, IOrderService orders)
    {
        _db = db;
        _currentUser = currentUser;
        _orders = orders;
    }

    // ------------------------------------------------------ delivery areas

    public async Task<IReadOnlyList<DeliveryZoneDto>> ListZonesAsync(CancellationToken ct = default)
    {
        var companyId = _currentUser.CompanyId;
        return await (
            from z in _db.DeliveryZones.AsNoTracking()
            where z.CompanyId == companyId && !z.IsDeleted
            orderby z.SortOrder, z.Name
            select new DeliveryZoneDto(z.Id, z.Name, z.Area, z.Fee, z.MinOrder, z.SortOrder)
        ).ToListAsync(ct);
    }

    public async Task<DeliveryZoneDto> CreateZoneAsync(DeliveryZoneUpsertRequest request, CancellationToken ct = default)
    {
        var name = ValidateZone(request);
        await AssertNameFreeAsync(name, exceptId: null, ct);

        var zone = new DeliveryZone
        {
            CompanyId = _currentUser.CompanyId,
            Name = name,
            Area = Truncate(request.Area, MaxAreaLength),
            Fee = request.Fee,
            MinOrder = request.MinOrder,
            IsActive = request.IsActive,
            SortOrder = request.SortOrder,
        };
        _db.DeliveryZones.Add(zone);
        await _db.SaveChangesAsync(ct);
        return ToDto(zone);
    }

    public async Task<DeliveryZoneDto> UpdateZoneAsync(Guid id, DeliveryZoneUpsertRequest request, CancellationToken ct = default)
    {
        var name = ValidateZone(request);
        var zone = await FindZoneAsync(id, ct);
        await AssertNameFreeAsync(name, exceptId: zone.Id, ct);

        zone.Name = name;
        zone.Area = Truncate(request.Area, MaxAreaLength);
        zone.Fee = request.Fee;
        zone.MinOrder = request.MinOrder;
        zone.IsActive = request.IsActive;
        zone.SortOrder = request.SortOrder;
        await _db.SaveChangesAsync(ct);
        return ToDto(zone);
    }

    /// <summary>Soft delete: an area that ever appeared on a checkout must not
    /// vanish from history, and the filtered unique index on (Company, Name)
    /// frees the name the moment IsDeleted flips.</summary>
    public async Task DeleteZoneAsync(Guid id, CancellationToken ct = default)
    {
        var zone = await FindZoneAsync(id, ct);
        _db.DeliveryZones.Remove(zone);
        await _db.SaveChangesAsync(ct);
    }

    private async Task<DeliveryZone> FindZoneAsync(Guid id, CancellationToken ct)
        => await _db.DeliveryZones.FirstOrDefaultAsync(
               z => z.Id == id && z.CompanyId == _currentUser.CompanyId && !z.IsDeleted, ct)
           ?? throw new AppException("That delivery area no longer exists.");

    private static string ValidateZone(DeliveryZoneUpsertRequest request)
    {
        var name = request.Name?.Trim() ?? string.Empty;
        if (name.Length == 0 || name.Length > MaxNameLength)
            throw new AppException("Give the area a name (up to 120 characters).");
        if (request.Fee < 0)
            throw new AppException("The delivery charge cannot be negative.");
        if (request.MinOrder is < 0)
            throw new AppException("The minimum order cannot be negative.");
        return name;
    }

    private async Task AssertNameFreeAsync(string name, Guid? exceptId, CancellationToken ct)
    {
        var companyId = _currentUser.CompanyId;
        var clash = await _db.DeliveryZones.AsNoTracking().AnyAsync(
            z => z.CompanyId == companyId && !z.IsDeleted && z.Name == name
                 && (exceptId == null || z.Id != exceptId), ct);
        if (clash)
            throw new AppException($"An area called '{name}' already exists.");
    }

    private static DeliveryZoneDto ToDto(DeliveryZone z)
        => new(z.Id, z.Name, z.Area, z.Fee, z.MinOrder, z.SortOrder);

    // ------------------------------------------------------------ web orders

    public async Task<IReadOnlyList<WebOrderAdminDto>> ListOrdersAsync(CancellationToken ct = default)
    {
        var companyId = _currentUser.CompanyId;

        var webOrders = await _db.WebOrders.AsNoTracking()
            .Include(w => w.Order).ThenInclude(o => o.Customer)
            .Include(w => w.Order).ThenInclude(o => o.Payments)
            .Where(w => w.CompanyId == companyId && !w.IsDeleted)
            .OrderByDescending(w => w.PlacedAtUtc)
            .Take(OrderListLimit)
            .ToListAsync(ct);

        var ids = webOrders.Select(w => w.Id).ToList();
        var attempts = ids.Count == 0
            ? new List<PaymentAttempt>()
            : await _db.PaymentAttempts.AsNoTracking()
                .Where(a => a.CompanyId == companyId && ids.Contains(a.WebOrderId) && !a.IsDeleted)
                .OrderByDescending(a => a.CreatedAtUtc)
                .ToListAsync(ct);
        var latestAttempt = attempts.GroupBy(a => a.WebOrderId)
            .ToDictionary(g => g.Key, g => g.First());

        return webOrders.Select(w =>
        {
            latestAttempt.TryGetValue(w.Id, out var attempt);
            return new WebOrderAdminDto(
                w.Id,
                w.Order.OrderNumber,
                w.TrackingCode,
                w.PlacedAtUtc,
                w.FulfilmentStatus.ToString(),
                WebOrderStatus.EffectivePayment(w).ToString(),
                w.PaymentMethod?.ToString().ToLowerInvariant() ?? "cash",
                w.Order.GrandTotalAmount,
                w.DeliveryFee ?? 0m,
                w.Order.Customer?.Name ?? "—",
                w.Phone,
                w.DeliveryAddress == "Pickup" ? null : w.DeliveryAddress,
                w.CustomerNote,
                w.FulfilmentNote,
                attempt?.LastDetail);
        }).ToList();
    }

    /// <summary>Moves one web order along the fulfilment ladder. Cancelling is
    /// the one status that reaches into the POS: the bill is cancelled through
    /// the ordinary service (with its guards — payments, kitchen-released
    /// lines), because a website saying "cancelled" while the counter still
    /// cooks it is the worst possible disagreement.</summary>
    public async Task UpdateFulfilmentAsync(Guid webOrderId, UpdateFulfilmentRequest request, CancellationToken ct = default)
    {
        if (!Enum.TryParse<WebFulfilmentStatus>(request.Status, ignoreCase: true, out var status))
            throw new AppException(
                "Unknown status '" + request.Status + "' — use Received, Preparing, OutForDelivery, Delivered or Cancelled.");

        var web = await _db.WebOrders
                .Include(w => w.Order)
                .FirstOrDefaultAsync(w => w.Id == webOrderId
                    && w.CompanyId == _currentUser.CompanyId && !w.IsDeleted, ct)
            ?? throw new AppException("That website order no longer exists.");

        var note = Truncate(request.Note, MaxNoteLength);

        if (status == WebFulfilmentStatus.Cancelled)
        {
            await _orders.CancelAsync(
                web.OrderId,
                new CancelOrderRequest(note ?? "Cancelled from the website panel"), ct);
        }

        web.FulfilmentStatus = status;
        web.StatusChangedAtUtc = DateTime.UtcNow;
        if (note != null)
            web.FulfilmentNote = note;

        await _db.SaveChangesAsync(ct);
    }

    /// <summary>Takes the money back off a paid web order. Every payment on the
    /// bill goes through <see cref="IOrderService.RemovePaymentAsync"/> (the
    /// ordinary reversal — same guards, same audit, same effect on Day End as
    /// the counter's own "remove payment"), so a refund can never disagree with
    /// the books. A closed bill refuses, with the service's own message: settle
    /// or void at the counter first.</summary>
    public async Task RefundPaymentAsync(Guid webOrderId, CancellationToken ct = default)
    {
        var web = await _db.WebOrders
                .Include(w => w.Order)
                .FirstOrDefaultAsync(w => w.Id == webOrderId
                    && w.CompanyId == _currentUser.CompanyId && !w.IsDeleted, ct)
            ?? throw new AppException("That website order no longer exists.");

        var payments = await _db.OrderPayments.AsNoTracking()
            .Where(p => p.OrderId == web.OrderId && !p.IsDeleted)
            .ToListAsync(ct);

        if (payments.Count == 0)
            throw new AppException("Nothing has been recorded against this order — there is nothing to refund.");

        foreach (var payment in payments)
            await _orders.RemovePaymentAsync(web.OrderId, payment.Id, ct);

        web.PaymentStatus = WebPaymentStatus.Refunded;
        web.PaidAtUtc = null;
        await _db.SaveChangesAsync(ct);
    }

    private static string? Truncate(string? value, int max)
    {
        if (string.IsNullOrEmpty(value)) return null;
        var trimmed = value.Trim();
        if (trimmed.Length == 0) return null;
        return trimmed.Length <= max ? trimmed : trimmed[..max];
    }
}
