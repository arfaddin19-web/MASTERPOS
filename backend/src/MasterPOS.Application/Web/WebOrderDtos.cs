namespace MasterPOS.Application.Web;

// The public contract between the marketing website (aqsa-kitchen) and the
// two anonymous endpoints under /api/web. Everything here is READ-ONLY for
// the site: it may see the online menu and place an order, nothing else.
//
// Prices are returned as plain numbers with no currency symbol — the site
// decides how to render them ("Rs 450"), so a currency change never needs an
// API change.

/// <summary>One dish that is published to the website
/// (<c>Product.IsOnlineVisible</c> + active + sellable at the POS).</summary>
public record WebMenuItemDto(
    Guid Id,
    string Name,
    string? Description,
    decimal Price,
    string? Category,
    string? ImagePath,
    int SortOrder);

/// <param name="ProductId">Must come from <c>GET /api/web/menu</c> — anything
/// else is rejected (400) so a crafted request cannot order an item the shop
/// has not published).</param>
/// <param name="Quantity">Whole or fractional units, 1..99.</param>
public record WebOrderLineRequest(Guid ProductId, decimal Quantity, string? Note);

/// <param name="SiteKey">Shared key proving the caller is THE shop's website
/// (it is in the page source by design — this stops stray bots and accidental
/// cross-site posts, not a determined attacker; rate limiting is the real
/// defence). Compared in constant time.</param>
/// <param name="Fulfilment">"pickup" or "delivery" — mapped to the POS
/// OrderType Takeaway / Delivery.</param>
/// <param name="Items">1..30 lines.</param>
public record CreateWebOrderRequest(
    string? SiteKey,
    string? CustomerName,
    string? Phone,
    string Fulfilment,
    string? Address,
    string? CustomerNote,
    IReadOnlyList<WebOrderLineRequest>? Items);

/// <summary>Returned on success — the site shows this as the confirmation and
/// stores it in the customer's browser for "my orders".</summary>
public record CreateWebOrderResponse(
    string OrderNumber,
    string TrackingCode,
    string OrderType,
    decimal GrandTotal,
    string Status,
    DateTime PlacedAtUtc);
