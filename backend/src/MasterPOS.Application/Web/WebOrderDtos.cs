namespace MasterPOS.Application.Web;

// The public contract between the marketing website (aqsa-kitchen) and the
// anonymous endpoints under /api/web, plus the authenticated admin endpoints
// under /api/website. Everything the site can see is READ-ONLY here: the
// published menu, the checkout options, one order's tracking view, and the
// two payment round-trips.
//
// Prices are returned as plain numbers with no currency symbol — the site
// decides how to render them ("Rs 450"), so a currency change never needs an
// API change.

/// <summary>One dish that is published to the website
/// (<c>Product.IsOnlineVisible</c> + active + sellable at the POS).</summary>
/// <param name="Available">False when the shop has run out — the site greys
/// the item out instead of letting a customer order something that would fail
/// at close-bill. Computed with the POS's own stock rules.</param>
/// <param name="Stock">How many more are on hand, or null when nothing is
/// tracked behind the item (a plain Service) or the shop allows negative
/// stock.</param>
public record WebMenuItemDto(
    Guid Id,
    string Name,
    string? Description,
    decimal Price,
    string? Category,
    string? ImagePath,
    int SortOrder,
    bool Available = true,
    decimal? Stock = null);

/// <param name="ProductId">Must come from <c>GET /api/web/menu</c> — anything
/// else is rejected (400) so a crafted request cannot order an item the shop
/// has not published).</param>
/// <param name="Quantity">Whole or fractional units, 1..99.</param>
public record WebOrderLineRequest(Guid ProductId, decimal Quantity, string? Note);

/// <param name="Fulfilment">"pickup" or "delivery" — mapped to the POS
/// OrderType Takeaway / Delivery.</param>
/// <param name="PaymentMethod">"cash" (pay on pickup/delivery), "fonepay" or
/// "esewa" — the last two start an online payment right after the order is
/// accepted (see <c>POST /api/web/orders/{code}/payment</c>).</param>
/// <param name="DeliveryZoneId">Required for delivery: the delivery AREA the
/// customer picked. The fee is read from that zone SERVER-SIDE — the request
/// never carries an amount.</param>
/// <param name="Items">1..30 lines.</param>
public record CreateWebOrderRequest(
    string? SiteKey,
    string? CustomerName,
    string? Phone,
    string Fulfilment,
    string? Address,
    string? CustomerNote,
    IReadOnlyList<WebOrderLineRequest>? Items,
    string PaymentMethod = "cash",
    Guid? DeliveryZoneId = null);

/// <summary>Returned on success — the site shows this as the confirmation and
/// stores it in the customer's browser for "my orders".</summary>
/// <param name="PaymentRequired">True for Fonepay/eSewa: the order exists but
/// is not settled until the customer pays; the site must show the payment step
/// instead of the plain confirmation.</param>
public record CreateWebOrderResponse(
    string OrderNumber,
    string TrackingCode,
    string OrderType,
    decimal GrandTotal,
    string Status,
    DateTime PlacedAtUtc,
    string PaymentMethod = "cash",
    decimal DeliveryFee = 0m,
    bool PaymentRequired = false);

// ---------------------------------------------------------- checkout options

/// <summary>A delivery area the shop has configured (name + what it costs).</summary>
public record DeliveryZoneDto(Guid Id, string Name, string? Area, decimal Fee, decimal? MinOrder, int SortOrder);

/// <summary>One payment method the checkout may offer. Availability is the
/// server's call: an online provider only appears when the shop has switched it
/// on AND filled in its credentials in Settings → Payment Modes.</summary>
public record PaymentMethodDto(string Code, string Label, string Hint, bool Enabled);

/// <summary>Everything the checkout needs to render before the customer picks:
/// which areas can be delivered to (with fees) and how they may pay.</summary>
public record CheckoutOptionsDto(
    bool DeliveryEnabled,
    IReadOnlyList<DeliveryZoneDto> DeliveryZones,
    IReadOnlyList<PaymentMethodDto> PaymentMethods);

// ------------------------------------------------------------------ tracking

public record TrackingLineDto(string Name, decimal Quantity, decimal UnitPrice, decimal LineTotal);

/// <summary>The customer's view of one order, reached ONLY by its 22-character
/// tracking code (never by OrderId — see WebOrder.TrackingCode).</summary>
public record OrderTrackingDto(
    string OrderNumber,
    string FulfilmentStatus,
    string PaymentStatus,
    string PaymentMethod,
    decimal SubTotal,
    decimal DeliveryFee,
    decimal GrandTotal,
    DateTime PlacedAtUtc,
    string? DeliveryAddress,
    IReadOnlyList<TrackingLineDto> Items);

// ----------------------------------------------------------- online payment

/// <param name="Method">"fonepay" or "esewa" — must be one the shop offers.</param>
public record StartPaymentRequest(string? SiteKey, string Method);

/// <summary>What the payment screen needs: the reference to poll with, an image
/// URL for the QR, and (eSewa) the provider's own payment page to open.</summary>
public record StartPaymentResponse(
    string Method,
    string Reference,
    string? CorrelationId,
    decimal Amount,
    string QrImageUrl,
    string? PaymentUrl,
    string StatusPath);

public record CheckPaymentRequest(string? SiteKey, string Reference, string? CorrelationId);

/// <param name="State">Provider state as we saw it (INITIATED/PENDING/COMPLETED
/// …) — surfaced so a stuck attempt explains itself instead of "not working".</param>
/// <param name="PaymentStatus">The ORDER's payment status after this poll
/// (Pending/Paid/Failed) — what the site renders.</param>
public record CheckPaymentResponse(bool Paid, bool Failed, string State, string? Detail, string PaymentStatus);

// ------------------------------------------------------------- admin panel

/// <summary>Create or edit a delivery area. <paramref name="Fee"/> is what the
/// checkout charges for it; <paramref name="MinOrder"/> (optional) is the
/// smallest basket that may pick that area.</summary>
public record DeliveryZoneUpsertRequest(
    string Name,
    string? Area,
    decimal Fee,
    decimal? MinOrder,
    bool IsActive = true,
    int SortOrder = 0);

/// <summary>One web order for the staff panel: the bill's money, who it is
/// for, where it is going, both status ladders, and whatever the payment
/// provider last said (so a stuck attempt explains itself).</summary>
public record WebOrderAdminDto(
    Guid Id,
    string OrderNumber,
    string TrackingCode,
    DateTime PlacedAtUtc,
    string FulfilmentStatus,
    string PaymentStatus,
    string PaymentMethod,
    decimal GrandTotal,
    decimal DeliveryFee,
    string CustomerName,
    string Phone,
    string? DeliveryAddress,
    string? CustomerNote,
    string? FulfilmentNote,
    string? LastPaymentDetail);

/// <param name="Status">Received | Preparing | OutForDelivery | Delivered |
/// Cancelled. Cancelling also cancels the POS bill — the two must never
/// disagree about whether food is coming.</param>
public record UpdateFulfilmentRequest(string Status, string? Note = null);
