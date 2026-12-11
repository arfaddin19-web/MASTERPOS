using System.IdentityModel.Tokens.Jwt;
using System.Security.Claims;
using System.Security.Cryptography;
using MasterPOS.Application.Auth;
using MasterPOS.Application.Common;
using MasterPOS.Application.Masters;
using MasterPOS.Application.Sales;
using MasterPOS.Application.Utility;
using MasterPOS.Application.Web;
using MasterPOS.Domain.Auth;
using MasterPOS.Domain.Common;
using MasterPOS.Domain.Masters;
using MasterPOS.Domain.Web;
using MasterPOS.Infrastructure.Persistence;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;

namespace MasterPOS.Api.Web;

/// <summary>Where a published item's picture sits on disk and how to label it
/// for the browser — the website menu's thumbnail source.</summary>
public sealed record PublishedImage(string FullPath, string ContentType);

/// <summary>
/// The bridge between the public website and the POS: turns
/// <c>POST /api/web/orders</c> into an ordinary open MasterPOS bill, exactly as
/// if a cashier had keyed it — same order number series, same pricing and
/// offers, same business-day guard, same stock rules — plus a
/// <see cref="WebOrder"/> side row carrying the tracking code.
///
/// THE IMPERSONATION TRICK (and why it is safe): <see cref="IOrderService"/>
/// and <see cref="IPartyService"/> read <see cref="ICurrentUserContext"/> —
/// company, branch, acting user — off the request's claims, because on a
/// website order there IS no logged-in person to read. So this service
/// resolves the tenant itself (config → request host → the install's only
/// company), resolves its branch, ensures a dedicated *website service user*
/// exists, and then builds that principal for the scope of this request
/// before calling the ordinary services. Nothing about the principal can be
/// influenced by the caller: it is minted server-side from configuration,
/// carries no permissions of its own (there is no [Authorize] to satisfy), and
/// dies with the request. The alternative — reimplementing order creation
/// without the guards — would fork order numbering and pricing, which is the
/// kind of duplication that rots.
///
/// ATOMICITY: everything after the impersonation runs inside ONE transaction
/// on the request's scoped DbContext, so a rejected line can never leave a
/// half-built order behind (the customer would see an error while the kitchen
/// saw a bill with three of their five items).
/// </summary>
public sealed class WebOrderIngestService
{
    private const string ServiceUsername = "website";
    private const string ServiceRoleName = "Website";
    private const string ServiceFullName = "Website Orders";

    private const int MaxItems = 30;
    private const decimal MaxQuantity = 99m;
    private const int MaxNoteLength = 300;      // Order.Note
    private const int MaxLineNoteLength = 120;  // OrderLine.Note
    private const int MaxAddressLength = 400;  // WebOrder.DeliveryAddress
    private const int MaxCustomerNoteLength = 500;
    private const int MaxPhoneLength = 30;
    private const int MaxNameLength = 120;
    private const int MaxDetailLength = 300;   // PaymentAttempt.LastDetail
    private const string DeliveryChargeProductName = "Delivery Charge";
    private const int TrackingCodeLength = 22;
    private const string TrackingAlphabet = "0123456789ABCDEFGHIJKLMNOPQRSTUVWXYZabcdefghijklmnopqrstuvwxyz";

    private readonly MasterPosDbContext _db;
    private readonly IOrderService _orders;
    private readonly IPartyService _parties;
    private readonly IPasswordHasher<User> _passwordHasher;
    private readonly ITenantResolver _tenantResolver;
    private readonly IFonepayQrService _fonepay;
    private readonly IEsewaQrService _esewa;
    private readonly WebOrderOptions _options;
    private readonly IHttpContextAccessor _http;

    public WebOrderIngestService(
        MasterPosDbContext db,
        IOrderService orders,
        IPartyService parties,
        IPasswordHasher<User> passwordHasher,
        ITenantResolver tenantResolver,
        IFonepayQrService fonepay,
        IEsewaQrService esewa,
        WebOrderOptions options,
        IHttpContextAccessor http)
    {
        _db = db;
        _orders = orders;
        _parties = parties;
        _passwordHasher = passwordHasher;
        _tenantResolver = tenantResolver;
        _fonepay = fonepay;
        _esewa = esewa;
        _options = options;
        _http = http;
    }

    /// <summary>Published menu: online-visible, active, POS-sellable items
    /// for one company. Anonymous callers get exactly this — never raw
    /// <c>Products</c>.</summary>
    public async Task<IReadOnlyList<WebMenuItemDto>> GetMenuAsync(CancellationToken ct = default)
    {
        var companyId = await ResolveCompanyIdAsync(ct);

        var items = await (
            from p in _db.Products.AsNoTracking()
            where p.CompanyId == companyId
                  && !p.IsDeleted
                  && p.IsActive
                  && p.IsOnlineVisible
                  && p.TrackInPos
                  // Consumable/Raw are internal inputs — AddLineAsync refuses
                  // them at the POS, so the site must not offer them either.
                  && p.ProductType != ProductType.Consumable
                  && p.ProductType != ProductType.Raw
            orderby p.SortOrder ?? 0, p.Name
            select new WebMenuItemDto(
                p.Id,
                p.Name,
                p.OnlineDescription,
                p.SalePrice,
                p.Category != null ? p.Category.Name : null,
                p.ImagePath,
                p.SortOrder ?? 0,
                // Expression trees allow neither optional nor NAMED arguments —
                // availability is filled in from the stock lookup just below.
                true,
                null)
        ).ToListAsync(ct);

        if (items.Count == 0) return items;

        // Availability uses the POS's OWN stock rules (same ledger, same
        // AllowNegativeStock switch, same Recipe/BOM semantics as close-bill),
        // so "Add" can never be offered for something the cashier would then
        // be unable to settle.
        var stock = await _orders.GetStockAsync(companyId, items.Select(i => i.Id).ToList(), ct);
        return items
            .Select(i => stock.TryGetValue(i.Id, out var s)
                ? i with { Available = s.Available, Stock = s.UnitsAvailable }
                : i)
            .ToList();
    }

    /// <summary>On-disk picture of a PUBLISHED item, for the website's menu
    /// thumbnails — the same file the POS uploads, so a dish's photo is edited
    /// once, in the product master, and both places show it.
    ///
    /// Returns null (→ 404) when the item is not published, has no picture, or
    /// the file is gone: an anonymous caller must not be able to fetch a photo
    /// of an item the shop has NOT put online, so this repeats the menu's
    /// publication filter rather than trusting the id.</summary>
    public async Task<PublishedImage?> GetPublishedImageAsync(Guid productId, CancellationToken ct)
    {
        var companyId = await ResolveCompanyIdAsync(ct);

        var storedName = await (
            from p in _db.Products.AsNoTracking()
            where p.Id == productId
                  && p.CompanyId == companyId
                  && !p.IsDeleted
                  && p.IsActive
                  && p.IsOnlineVisible
                  && p.TrackInPos
                  && p.ProductType != ProductType.Consumable
                  && p.ProductType != ProductType.Raw
                  && p.ImagePath != null
            select p.ImagePath
        ).FirstOrDefaultAsync(ct);

        if (string.IsNullOrEmpty(storedName)) return null;

        // ImagePath is data, never a path we may trust to stay inside the
        // storage root — strip any directory part before combining.
        var path = System.IO.Path.Combine(
            ProductService.ImageStorageRoot, System.IO.Path.GetFileName(storedName));

        if (!System.IO.File.Exists(path)) return null;

        var contentType = System.IO.Path.GetExtension(path).ToLowerInvariant() switch
        {
            ".png" => "image/png",
            ".webp" => "image/webp",
            ".gif" => "image/gif",
            _ => "image/jpeg",
        };

        return new PublishedImage(path, contentType);
    }

    /// <summary>Place one order. Throws <see cref="AppException"/> for every
    /// customer-fixable problem (the controller turns those into 400s).</summary>
    public async Task<CreateWebOrderResponse> PlaceAsync(CreateWebOrderRequest request, CancellationToken ct = default)
    {
        ValidateShape(request);
        var paymentMethod = ParsePaymentMethod(request.PaymentMethod);

        // --- Resolve WHOSE data this is, before anything is written ---------
        var companyId = await ResolveCompanyIdAsync(ct);

        // The checkout only OFFERS a provider that is switched on (see
        // GetCheckoutOptionsAsync) — enforce the same rule here, so a crafted
        // request cannot pick a method the shop never enabled and then fail
        // at the provider with a confusing error.
        if (paymentMethod != WebPaymentMethod.Cash
            && !await IsProviderAvailableAsync(companyId, paymentMethod, ct))
            throw new AppException($"Paying with {Label(paymentMethod)} is not available right now — please choose cash.");

        var branchId = await ResolveBranchIdAsync(companyId, ct);
        var websiteUserId = await EnsureWebsiteUserAsync(companyId, branchId, ct);

        // From here on the request looks exactly like an ordinary signed-in
        // request, so every existing service behaves byte-for-byte as it does
        // at the counter (tenant filter, branch filter, audit attribution).
        Impersonate(companyId, branchId, websiteUserId);

        await using var tx = await _db.Database.BeginTransactionAsync(ct);

        // Validate the cart against the LIVE menu first, while there is still
        // nothing to roll back. Returns the shelf prices so the delivery
        // minimum can be checked against server-side numbers.
        var prices = await AssertProductsAreSellableAsync(companyId, request.Items!, ct);
        var itemsSubTotal = request.Items!.Sum(l => prices[l.ProductId] * l.Quantity);

        var isDelivery = IsDelivery(request.Fulfilment!);

        // The DELIVERY CHARGE comes from the shop's configured area, computed
        // here — the request carries only WHICH area, never an amount.
        DeliveryZone? zone = null;
        decimal deliveryFee = 0m;
        if (isDelivery)
        {
            zone = await ResolveDeliveryZoneAsync(companyId, request.DeliveryZoneId, ct);
            deliveryFee = zone.Fee;
            if (zone.MinOrder is decimal min && min > 0 && itemsSubTotal < min)
                throw new AppException(
                    $"The {zone.Name} area needs a minimum order of {min:0} — your basket adds up to {itemsSubTotal:0}.");
        }

        var customerId = await ResolveCustomerAsync(
            companyId, branchId, request.CustomerName!.Trim(), request.Phone!.Trim(),
            isDelivery ? request.Address : null, ct);

        var orderType = isDelivery ? OrderType.Delivery : OrderType.Takeaway;
        var order = await _orders.CreateAsync(
            new CreateOrderRequest(
                orderType.ToString(),
                TableId: null,
                GuestCount: null,
                CustomerId: customerId,
                Note: BuildOrderNote(request, isDelivery),
                // Null terminal = the web order is not tied to a counter: no
                // device lock, no POS-session gate, and it collects cash at
                // handover instead of at a till.
                TerminalName: null),
            ct);

        foreach (var line in request.Items!)
        {
            await _orders.AddLineAsync(
                order.Id,
                new AddOrderLineRequest(
                    line.ProductId,
                    line.Quantity,
                    Truncate(line.Note?.Trim(), MaxLineNoteLength)),
                ct);
        }

        // Delivery is a real line on the real bill (so the counter, the KOT
        // and the journal all see it), priced with the zone's fee.
        if (deliveryFee > 0)
        {
            var deliveryProductId = await EnsureDeliveryChargeProductAsync(companyId, ct);
            await _orders.AddLineAsync(
                order.Id,
                new AddOrderLineRequest(
                    deliveryProductId, 1, $"Delivery charge — {zone!.Name}", deliveryFee),
                ct);
        }

        var trackingCode = await NewTrackingCodeAsync(companyId, ct);
        var placedAt = DateTime.UtcNow;

        _db.WebOrders.Add(new WebOrder
        {
            CompanyId = companyId,
            OrderId = order.Id,
            WebCustomerId = null,               // guest checkout: no account needed
            DeliveryZoneId = zone?.Id,
            DeliveryFee = deliveryFee,
            DeliveryAddress = isDelivery
                ? Truncate(request.Address!.Trim(), MaxAddressLength)!
                : "Pickup",
            Phone = request.Phone!.Trim(),
            TrackingCode = trackingCode,
            FulfilmentStatus = WebFulfilmentStatus.Received,
            PaymentStatus = WebPaymentStatus.Pending,
            PaymentMethod = paymentMethod,
            CustomerNote = Truncate(request.CustomerNote?.Trim(), MaxCustomerNoteLength),
            PlacedAtUtc = placedAt,
        });
        await _db.SaveChangesAsync(ct);

        await tx.CommitAsync(ct);

        // Totals AFTER the lines exist (offers and VAT recalculate per line).
        var final = await _orders.GetAsync(order.Id, ct);
        return new CreateWebOrderResponse(
            final.OrderNumber,
            trackingCode,
            final.OrderType,
            final.GrandTotalAmount,
            final.Status,
            placedAt,
            paymentMethod.ToString().ToLowerInvariant(),
            deliveryFee,
            PaymentRequired: paymentMethod != WebPaymentMethod.Cash);
    }

    // ------------------------------------------------------------------
    // Checkout options: what the customer may choose
    // ------------------------------------------------------------------

    /// <summary>Everything the checkout renders before the customer picks:
    /// the delivery areas the shop has configured (with their fees) and the
    /// payment methods it actually accepts — an online provider only appears
    /// when it is switched on in Settings → Payment Modes.</summary>
    public async Task<CheckoutOptionsDto> GetCheckoutOptionsAsync(CancellationToken ct = default)
    {
        var companyId = await ResolveCompanyIdAsync(ct);

        var zones = await (
            from z in _db.DeliveryZones.AsNoTracking()
            where z.CompanyId == companyId && !z.IsDeleted && z.IsActive
            orderby z.SortOrder, z.Name
            select new DeliveryZoneDto(z.Id, z.Name, z.Area, z.Fee, z.MinOrder, z.SortOrder)
        ).ToListAsync(ct);

        // One availability rule for the whole feature (this list, order
        // placement and payment start all ask the same helper).
        var methods = new List<PaymentMethodDto>
        {
            new("cash", "Cash on delivery",
                "Pay when your order arrives, or when you collect it.", true),
            new("fonepay", "Fonepay",
                "Scan the QR with the Fonepay app and approve the payment.",
                await IsProviderAvailableAsync(companyId, WebPaymentMethod.Fonepay, ct)),
            new("esewa", "eSewa",
                "Continue in the eSewa app to pay.",
                await IsProviderAvailableAsync(companyId, WebPaymentMethod.ESewa, ct)),
        };

        return new CheckoutOptionsDto(zones.Count > 0, zones, methods);
    }

    // ------------------------------------------------------------------
    // Tracking (the customer, with their code)
    // ------------------------------------------------------------------

    /// <summary>One order's public view, reachable ONLY by its 22-character
    /// tracking code. The code is the credential: it is unguessable, and the
    /// lookup is scoped to the tenant and compared ORDINALLY — SQL Server's
    /// default collation is case-insensitive, and these codes are
    /// case-sensitive.</summary>
    public async Task<OrderTrackingDto> GetTrackingAsync(string trackingCode, CancellationToken ct = default)
    {
        // Settle anything that arrived while nobody was watching (the customer
        // paid and closed the tab) BEFORE reading — this page is often the
        // first place anyone looks. Best-effort: never breaks the lookup.
        await RefreshPendingPaymentsAsync(3, ct);

        var web = await FindByTrackingCodeAsync(trackingCode, ct);
        var order = web.Order;

        var lines = await (
            from l in _db.OrderLines.AsNoTracking()
            where l.OrderId == order.Id && !l.IsDeleted
            orderby l.Id
            select new TrackingLineDto(l.Product.Name, l.Quantity, l.UnitPrice, l.LineTotalAmount)
        ).ToListAsync(ct);

        var fee = web.DeliveryFee ?? 0m;
        return new OrderTrackingDto(
            order.OrderNumber,
            web.FulfilmentStatus.ToString(),
            WebOrderStatus.EffectivePayment(web).ToString(),
            web.PaymentMethod?.ToString().ToLowerInvariant() ?? "cash",
            order.SubTotalAmount - fee,     // goods only: the fee is its own line
            fee,
            order.GrandTotalAmount,
            web.PlacedAtUtc,
            web.DeliveryAddress == "Pickup" ? null : web.DeliveryAddress,
            lines);
    }

    // ------------------------------------------------------------------
    // Online payment (Fonepay QR / eSewa intent)
    // ------------------------------------------------------------------

    /// <summary>Mints a payment for an existing order. The provider is called
    /// FIRST and the attempt is stored second, so the customer can never be
    /// shown a QR whose reference we are not polling — a lost response means
    /// no QR, not an orphaned payment.</summary>
    public async Task<StartPaymentResponse> StartPaymentAsync(
        string trackingCode, StartPaymentRequest request, CancellationToken ct = default)
    {
        var method = ParseOnlineMethod(request.Method);
        var web = await FindByTrackingCodeAsync(trackingCode, ct);

        if (!await IsProviderAvailableAsync(web.CompanyId, method, ct))
            throw new AppException($"Paying with {Label(method)} is not available right now — please pay cash instead.");

        if (web.PaymentStatus == WebPaymentStatus.Paid)
            throw new AppException("This order is already paid.");
        if (web.Order.Status is OrderStatus.Cancelled or OrderStatus.Paid)
            throw new AppException("This order can no longer be paid.");
        if (web.PaymentMethod is not null && web.PaymentMethod != method)
            throw new AppException("This order was placed with a different payment method — start again to change it.");

        var amount = web.Order.GrandTotalAmount - web.Order.AmountPaid;
        if (amount <= 0)
            throw new AppException("This order is already paid.");

        // The provider services read the tenant off ICurrentUserContext, so
        // the request has to look signed-in for the duration of the call.
        await ImpersonateForAsync(web, ct);

        string reference;
        string? correlationId = null;
        string payload;
        if (method == WebPaymentMethod.Fonepay)
        {
            var created = await _fonepay.CreateAsync(amount, null, ct);
            reference = created.Prn;
            payload = created.QrPayload;
        }
        else
        {
            var created = await _esewa.CreateAsync(amount, null, ct);
            reference = created.BookingId;
            correlationId = created.CorrelationId;
            payload = created.QrPayload;
        }

        _db.PaymentAttempts.Add(new PaymentAttempt
        {
            CompanyId = web.CompanyId,
            WebOrderId = web.Id,
            Method = method,
            Reference = reference,
            CorrelationId = correlationId,
            QrPayload = payload,
            Amount = amount,
            Status = WebPaymentAttemptStatus.Initiated,
        });
        await _db.SaveChangesAsync(ct);

        return new StartPaymentResponse(
            Label(method).ToLowerInvariant(),
            reference,
            correlationId,
            amount,
            $"/api/web/orders/{trackingCode}/payment/qr.png?reference={Uri.EscapeDataString(reference)}",
            method == WebPaymentMethod.ESewa ? payload : null,
            $"/api/web/orders/{trackingCode}/payment/status");
    }

    /// <summary>Polls one attempt. Idempotent: once an attempt is Paid every
    /// later poll answers from OUR row instead of asking the provider again,
    /// and the money is recorded exactly once even if two tabs poll together
    /// (the second transaction waits on the row lock, then sees Paid).</summary>
    public async Task<CheckPaymentResponse> CheckPaymentAsync(
        string trackingCode, CheckPaymentRequest request, CancellationToken ct = default)
    {
        var web = await FindByTrackingCodeAsync(trackingCode, ct);
        var attempt = await FindAttemptAsync(web, request.Reference, ct);
        if (attempt == null)
            throw new AppException("That payment does not belong to this order.");

        if (attempt.Status == WebPaymentAttemptStatus.Paid)
            return new CheckPaymentResponse(true, false, "COMPLETED", attempt.LastDetail, nameof(WebPaymentStatus.Paid));
        if (attempt.Status == WebPaymentAttemptStatus.Failed)
            return new CheckPaymentResponse(false, true, "FAILED", attempt.LastDetail, nameof(WebPaymentStatus.Pending));

        return await PollAttemptAsync(web, attempt, ct);
    }

    /// <summary>Settles online payments that arrived while nobody was watching:
    /// the customer pays, closes the tab, and the 5-second poll dies with it —
    /// leaving the money taken but the order Pending. Runs on the two reads
    /// that care (the staff panel and the customer's tracker), which gives the
    /// value a provider webhook would without needing a public callback
    /// endpoint or any provider configuration.
    ///
    /// Capped and self-throttling: at most <paramref name="maxChecks"/>
    /// attempts per call, and only ones older than 15s that have not been
    /// checked in the last 60s (an attempt's ModifiedAtUtc doubles as
    /// "checked at"). Every check is best-effort — a provider outage must
    /// never take down the page that asked for it.</summary>
    public async Task<int> RefreshPendingPaymentsAsync(int maxChecks, CancellationToken ct = default)
    {
        if (maxChecks <= 0) return 0;

        var now = DateTime.UtcNow;
        var candidates = await _db.PaymentAttempts.AsNoTracking()
            .Where(a => a.Status == WebPaymentAttemptStatus.Initiated
                        && a.CreatedAtUtc <= now.AddSeconds(-15)
                        && (a.ModifiedAtUtc == null || a.ModifiedAtUtc <= now.AddSeconds(-60)))
            .OrderByDescending(a => a.CreatedAtUtc)
            .Take(maxChecks)
            .ToListAsync(ct);

        var settled = 0;
        foreach (var candidate in candidates)
        {
            try
            {
                var web = await _db.WebOrders.AsNoTracking()
                    .Include(w => w.Order).ThenInclude(o => o.Payments)
                    .FirstOrDefaultAsync(w => w.Id == candidate.WebOrderId && !w.IsDeleted, ct);
                if (web == null) continue;

                var result = await PollAttemptAsync(web, candidate, ct);
                if (result.Paid) settled++;
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested)
            {
                throw;
            }
            catch (Exception)
            {
                // Best-effort by design: a provider being unreachable, badly
                // configured or simply slow must not break the tracker or the
                // panel that triggered the sweep. The attempt stays Initiated
                // and the next read tries again (the throttle keeps that to
                // once a minute per attempt).
            }
        }

        return settled;
    }

    /// <summary>Asks the provider about ONE attempt and settles it if the money
    /// has arrived — the single place payment confirmation happens, shared by
    /// the customer's poll and by the reconciliation sweep above.
    ///
    /// Idempotent (the attempt is re-read INSIDE the transaction, so two
    /// callers cannot both record the money) and self-throttling: it stamps
    /// ModifiedAtUtc as "checked at", which is what the sweep's window reads.</summary>
    private async Task<CheckPaymentResponse> PollAttemptAsync(WebOrder web, PaymentAttempt attempt, CancellationToken ct)
    {
        await ImpersonateForAsync(web, ct);

        bool paid;
        string? detail;
        if (attempt.Method == WebPaymentMethod.Fonepay)
        {
            var status = await _fonepay.CheckStatusAsync(attempt.Reference, ct);
            paid = status.Paid;
            detail = status.Detail;
        }
        else
        {
            var status = await _esewa.CheckStatusAsync(attempt.Reference, attempt.CorrelationId ?? string.Empty, ct);
            paid = status.Paid;
            detail = status.Detail;
        }

        await using var tx = await _db.Database.BeginTransactionAsync(ct);

        var live = await _db.PaymentAttempts.FirstAsync(a => a.Id == attempt.Id, ct);
        if (live.Status == WebPaymentAttemptStatus.Paid)
        {
            await tx.CommitAsync(ct);
            return new CheckPaymentResponse(true, false, "COMPLETED", live.LastDetail, nameof(WebPaymentStatus.Paid));
        }

        live.LastDetail = Truncate(detail, MaxDetailLength);
        live.ModifiedAtUtc = DateTime.UtcNow;      // "checked at" for the sweep
        var failed = !paid && IsProviderFailure(detail);

        if (paid)
        {
            live.Status = WebPaymentAttemptStatus.Paid;
            live.PaidAtUtc = DateTime.UtcNow;

            // Money onto the bill through the SAME path the counter uses, so
            // Day End, the journal and the reports see it identically.
            await _orders.AddPaymentAsync(
                web.OrderId,
                new AddPaymentRequest(
                    live.Amount,
                    live.Method == WebPaymentMethod.Fonepay ? nameof(PaymentMode.Fonepay) : nameof(PaymentMode.ESewa),
                    $"Website — {Label(live.Method)}",
                    ChequeBankName: null,
                    ChequeNumber: null,
                    ChequeDate: null),
                ct);

            // Re-read the web row TRACKED: FindByTrackingCodeAsync loads it
            // AsNoTracking, and assigning to an untracked entity persists
            // nothing — the payment would land while PaymentStatus stayed
            // Pending (found by reading the code; the derived status had been
            // quietly masking it).
            var liveWeb = await _db.WebOrders.FirstAsync(w => w.Id == web.Id, ct);
            liveWeb.PaymentStatus = WebPaymentStatus.Paid;
            liveWeb.PaidAtUtc = DateTime.UtcNow;
            if (live.Method == WebPaymentMethod.Fonepay)
                liveWeb.FonepayPrn = live.Reference;
        }
        else if (failed)
        {
            // The provider said no. The ORDER stays Pending — the customer may
            // simply try again, which mints a fresh attempt.
            live.Status = WebPaymentAttemptStatus.Failed;
        }

        await _db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);

        return new CheckPaymentResponse(
            paid,
            failed,
            paid ? "COMPLETED" : failed ? "FAILED" : "PENDING",
            live.LastDetail,
            paid ? nameof(WebPaymentStatus.Paid) : nameof(WebPaymentStatus.Pending));
    }

    /// <summary>The stored QR payload for one attempt (never re-minted — a
    /// second provider call would create a second reference nobody polls).
    /// Null when the code/reference pair does not match an attempt.</summary>
    public async Task<string?> GetQrPayloadAsync(string trackingCode, string? reference, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(reference)) return null;
        var web = await FindByTrackingCodeAsync(trackingCode, ct);
        var attempt = await FindAttemptAsync(web, reference, ct);
        return attempt == null || string.IsNullOrWhiteSpace(attempt.QrPayload) ? null : attempt.QrPayload;
    }

    // ------------------------------------------------------------------
    // Helpers for the above
    // ------------------------------------------------------------------

    /// <summary>Loads one web order by its tracking code, WITH its bill and
    /// payments (Order.AmountPaid is computed from the Payments collection, so
    /// skipping the include would silently read zero).</summary>
    private async Task<WebOrder> FindByTrackingCodeAsync(string trackingCode, CancellationToken ct)
    {
        var code = trackingCode?.Trim() ?? string.Empty;
        if (code.Length == 0)
            throw new AppException("Enter the tracking code from your confirmation.");

        var companyId = await ResolveCompanyIdAsync(ct);
        var candidates = await _db.WebOrders.AsNoTracking()
            .Include(w => w.Order).ThenInclude(o => o.Payments)
            .Where(w => w.CompanyId == companyId && !w.IsDeleted && w.TrackingCode == code)
            .ToListAsync(ct);

        // Ordinal on purpose: SQL Server's default collation would let
        // "aBc" find "AbC", and these codes are case-sensitive.
        var match = candidates.FirstOrDefault(w => string.Equals(w.TrackingCode, code, StringComparison.Ordinal));
        if (match == null)
            throw new AppException("No order matches that tracking code — check the code from your confirmation.");
        return match;
    }

    private async Task<PaymentAttempt?> FindAttemptAsync(WebOrder web, string? reference, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(reference)) return null;
        var attempts = await _db.PaymentAttempts.AsNoTracking()
            .Where(a => a.CompanyId == web.CompanyId && a.WebOrderId == web.Id && !a.IsDeleted)
            .ToListAsync(ct);
        return attempts.FirstOrDefault(a => string.Equals(a.Reference, reference, StringComparison.Ordinal));
    }

    /// <summary>Makes the request look signed-in as the website service user of
    /// THIS order's tenant — the provider services and AddPaymentAsync all read
    /// company/branch/acting-user from the claims.</summary>
    private async Task ImpersonateForAsync(WebOrder web, CancellationToken ct)
    {
        var websiteUserId = await EnsureWebsiteUserAsync(web.CompanyId, web.Order.BranchId, ct);
        Impersonate(web.CompanyId, web.Order.BranchId, websiteUserId);
    }

    private static WebPaymentMethod ParsePaymentMethod(string? raw)
    {
        var value = (raw ?? "cash").Trim();
        if (value.Equals("cash", StringComparison.OrdinalIgnoreCase)) return WebPaymentMethod.Cash;
        if (value.Equals("fonepay", StringComparison.OrdinalIgnoreCase)) return WebPaymentMethod.Fonepay;
        if (value.Equals("esewa", StringComparison.OrdinalIgnoreCase)) return WebPaymentMethod.ESewa;
        throw new AppException("Choose how you would like to pay: cash, Fonepay or eSewa.");
    }

    /// <summary>Cash can never start an online payment — only the two
    /// providers can, and only for an order that chose them.</summary>
    private static WebPaymentMethod ParseOnlineMethod(string? raw)
    {
        var value = (raw ?? string.Empty).Trim();
        if (value.Equals("fonepay", StringComparison.OrdinalIgnoreCase)) return WebPaymentMethod.Fonepay;
        if (value.Equals("esewa", StringComparison.OrdinalIgnoreCase)) return WebPaymentMethod.ESewa;
        throw new AppException("Choose Fonepay or eSewa to pay online.");
    }

    private static string Label(WebPaymentMethod method)
        => method == WebPaymentMethod.ESewa ? "eSewa" : method.ToString();

    /// <summary>Is this provider usable right now — switched on AND its QR
    /// credentials configured? One rule, used by the checkout options, by
    /// order placement and by payment start, so all three agree.</summary>
    private async Task<bool> IsProviderAvailableAsync(Guid companyId, WebPaymentMethod method, CancellationToken ct)
    {
        var code = method == WebPaymentMethod.Fonepay ? "Fonepay" : "ESewa";
        return await _db.PaymentModeSettings.AsNoTracking().AnyAsync(
            m => m.CompanyId == companyId && m.Code == code
                 && m.IsEnabled && m.IsDynamicQrEnabled, ct);
    }

    /// <summary>A detail string the provider uses to say "this reference is
    /// dead" (as opposed to "not yet"). PENDING must never become Failed just
    /// because nothing has arrived yet.</summary>
    private static bool IsProviderFailure(string? detail)
    {
        if (string.IsNullOrWhiteSpace(detail)) return false;
        var d = detail.ToUpperInvariant();
        return d.Contains("NOT_FOUND") || d.Contains("CANCEL") || d.Contains("EXPIRE")
            || d.Contains("FAILED") || d.Contains("INVALID") || d.Contains("REJECT");
    }

    private async Task<DeliveryZone> ResolveDeliveryZoneAsync(Guid companyId, Guid? zoneId, CancellationToken ct)
    {
        if (zoneId is not Guid id || id == Guid.Empty)
            throw new AppException("Choose the delivery area for your address.");

        var zone = await _db.DeliveryZones.AsNoTracking()
            .FirstOrDefaultAsync(z => z.Id == id && z.CompanyId == companyId && !z.IsDeleted && z.IsActive, ct);
        if (zone == null)
            throw new AppException("That delivery area is no longer available — pick another one.");
        return zone;
    }

    /// <summary>The Service product the delivery fee is billed as — created on
    /// first use so a shop never has to set one up by hand, and an existing
    /// product already named "Delivery Charge" is reused instead of duplicated.</summary>
    private async Task<Guid> EnsureDeliveryChargeProductAsync(Guid companyId, CancellationToken ct)
    {
        var existing = await _db.Products.AsNoTracking()
            .FirstOrDefaultAsync(p => p.CompanyId == companyId && !p.IsDeleted
                && p.ProductType == ProductType.Service
                && p.Name == DeliveryChargeProductName, ct);
        if (existing != null) return existing.Id;

        var unit = await _db.Units.AsNoTracking()
            .Where(u => u.CompanyId == companyId && !u.IsDeleted)
            .OrderBy(u => u.Name)
            .FirstOrDefaultAsync(ct);
        if (unit == null)
            throw new AppException("This shop has no unit of measure yet — add one in Masters before taking delivery orders.");

        // ItemCode is unique per company: start with the obvious one and add a
        // suffix only if the shop already spent it on something else.
        var itemCode = "DELIVERY";
        if (await _db.Products.AnyAsync(p => p.CompanyId == companyId && p.ItemCode == itemCode, ct))
            itemCode = "DELIVERY-" + Guid.NewGuid().ToString("N").Substring(0, 6);

        var product = new Product
        {
            CompanyId = companyId,
            Name = DeliveryChargeProductName,
            ItemCode = itemCode,
            ProductType = ProductType.Service,
            UnitId = unit.Id,
            PurchasePrice = 0m,
            SalePrice = 0m,          // the fee is passed per line (the zone's amount)
            IsVatApplicable = true,
            ReorderLevel = 0m,
            TrackInPos = true,
            IsActive = true,
        };
        _db.Products.Add(product);
        await _db.SaveChangesAsync(ct);
        return product.Id;
    }

    // ------------------------------------------------------------------
    // Validation (all customer-fixable → AppException → 400)
    // ------------------------------------------------------------------

    private static void ValidateShape(CreateWebOrderRequest request)
    {
        if (string.IsNullOrWhiteSpace(request.CustomerName) || request.CustomerName.Trim().Length > MaxNameLength)
            throw new AppException("Please tell us your name.");
        if (string.IsNullOrWhiteSpace(request.Phone) || request.Phone.Trim().Length > MaxPhoneLength)
            throw new AppException("Please give a phone number we can call you on.");
        if (!IsFulfilment(request.Fulfilment))
            throw new AppException("Choose pickup or delivery.");
        if (IsDelivery(request.Fulfilment) && string.IsNullOrWhiteSpace(request.Address))
            throw new AppException("A delivery address is needed for delivery orders.");
        if (request.CustomerNote != null && request.CustomerNote.Trim().Length > MaxCustomerNoteLength)
            throw new AppException("Your note is too long — please keep it under 500 characters.");

        if (request.Items == null || request.Items.Count == 0)
            throw new AppException("Your basket is empty.");
        if (request.Items.Count > MaxItems)
            throw new AppException($"An order can hold at most {MaxItems} lines.");

        foreach (var line in request.Items)
        {
            if (line.ProductId == Guid.Empty)
                throw new AppException("One of the items in your basket is not available.");
            if (line.Quantity <= 0)
                throw new AppException("Quantities must be at least 1.");
            if (line.Quantity > MaxQuantity)
                throw new AppException($"The maximum quantity per item is {MaxQuantity:0}.");
        }
    }

    private static bool IsFulfilment(string? value)
        => value != null && (value.Trim().Equals("pickup", StringComparison.OrdinalIgnoreCase)
                          || value.Trim().Equals("delivery", StringComparison.OrdinalIgnoreCase));

    private static bool IsDelivery(string value)
        => value.Trim().Equals("delivery", StringComparison.OrdinalIgnoreCase);

    /// <summary>Every requested line must exist AND be published to the web.
    /// Checked in ONE query so a bad id can't be discovered half-way through
    /// creating the bill. Returns each item's shelf price, which is what the
    /// delivery minimum is measured against (server-side numbers only).</summary>
    private async Task<Dictionary<Guid, decimal>> AssertProductsAreSellableAsync(
        Guid companyId, IReadOnlyList<WebOrderLineRequest> lines, CancellationToken ct)
    {
        var ids = lines.Select(l => l.ProductId).Distinct().ToList();
        var found = await (
            from p in _db.Products.AsNoTracking()
            where ids.Contains(p.Id) && p.CompanyId == companyId && !p.IsDeleted
            select new
            {
                p.Id, p.Name, p.SalePrice, p.IsActive, p.TrackInPos, p.IsOnlineVisible, p.ProductType,
            }).ToListAsync(ct);

        var byId = found.ToDictionary(p => p.Id);
        var prices = new Dictionary<Guid, decimal>();
        foreach (var id in ids)
        {
            if (!byId.TryGetValue(id, out var p))
                throw new AppException("One of the items in your basket is no longer available.");
            // Same message for "never published" and "taken down since you
            // added it" — the public site must not become a product oracle.
            if (!p.IsActive || !p.TrackInPos || !p.IsOnlineVisible
                || p.ProductType is ProductType.Consumable or ProductType.Raw)
                throw new AppException($"'{p.Name}' is no longer available.");
            prices[id] = p.SalePrice;
        }

        // Stock: the same rules close-bill enforces, checked against the
        // QUANTITY REQUESTED (grouped, so two lines of the same dish count
        // together). Without this, "1 left" would happily accept an order for
        // three and fail when the cashier settles it.
        var stock = await _orders.GetStockAsync(companyId, ids, ct);
        var needed = lines.GroupBy(l => l.ProductId).ToDictionary(g => g.Key, g => g.Sum(l => l.Quantity));
        foreach (var pair in needed)
        {
            if (!byId.TryGetValue(pair.Key, out var p)) continue;   // already reported above
            if (!stock.TryGetValue(pair.Key, out var s) || !s.Available)
                throw new AppException($"'{p.Name}' is out of stock right now.");
            if (s.UnitsAvailable is decimal units && units < pair.Value)
                throw new AppException(
                    units <= 0
                        ? $"'{p.Name}' is out of stock right now."
                        : $"Only {units:0.###} of '{p.Name}' left — order {units:0.###} or fewer.");
        }

        return prices;
    }

    // ------------------------------------------------------------------
    // Tenant / branch / service user
    // ------------------------------------------------------------------

    private async Task<Guid> ResolveCompanyIdAsync(CancellationToken ct)
    {
        if (_options.CompanyId is Guid configured)
        {
            var exists = await _db.Companies.AsNoTracking()
                .AnyAsync(c => c.Id == configured && !c.IsDeleted, ct);
            if (!exists)
                throw new AppException("WebOrders:CompanyId does not match a company on this install.");
            return configured;
        }

        // Branded host (Cloud) → that tenant. ResolveHostAsync NEVER throws —
        // unlike ResolveAsync, which answers "Organisation code is required."
        // when the host carries no tenant, because that contract belongs to
        // the LOGIN form (there is an org field to demand). A website request
        // has no org field: an unresolvable host simply falls through to the
        // single-company rule below.
        var http = HttpContextOrThrow();
        var hostTenant = await _tenantResolver.ResolveHostAsync(http.Request.Host.Value, ct);
        if (hostTenant is not null)
        {
            // HostTenantInfo carries the slug, not the id (it exists to brand
            // the login page), so finish the lookup here: Companies is the
            // tenant root and carries no CompanyId, so no filter hides it.
            var bySlug = await _db.Companies.AsNoTracking()
                .Where(c => c.Slug == hostTenant.Slug && !c.IsDeleted)
                .Select(c => (Guid?)c.Id)
                .FirstOrDefaultAsync(ct);
            if (bySlug is Guid resolved) return resolved;
        }

        // OnPrem: exactly one company, unambiguous by construction.
        var companies = await _db.Companies.AsNoTracking()
            .Where(c => !c.IsDeleted)
            .OrderBy(c => c.Name)
            .Select(c => c.Id)
            .Take(2)
            .ToListAsync(ct);

        if (companies.Count == 0)
            throw new AppException("This install has no company set up yet.");
        if (companies.Count > 1)
            throw new AppException(
                "More than one company is installed — set WebOrders:CompanyId, or call this endpoint from the shop's branded host.");

        return companies[0];
    }

    private async Task<Guid> ResolveBranchIdAsync(Guid companyId, CancellationToken ct)
    {
        if (_options.BranchId is Guid configured)
        {
            var ok = await _db.Branches.AsNoTracking()
                .AnyAsync(b => b.Id == configured && b.CompanyId == companyId && !b.IsDeleted && b.IsActive, ct);
            if (!ok)
                throw new AppException("WebOrders:BranchId does not match an active branch of that company.");
            return configured;
        }

        // Primary branch first, then the rest — a single-branch install gets
        // its only branch either way.
        var branches = await _db.Branches.AsNoTracking()
            .Where(b => b.CompanyId == companyId && !b.IsDeleted && b.IsActive)
            .OrderByDescending(b => b.IsPrimary)
            .ThenBy(b => b.Name)
            .Take(2)
            .ToListAsync(ct);

        if (branches.Count == 0)
            throw new AppException("The shop has no active branch, so website orders cannot be routed.");
        return branches[0].Id;
    }

    /// <summary>
    /// The dedicated "website" service user. Created once, on the first
    /// website order, so every bill and audit row carries a real FK-able user
    /// (<c>Order.CashierUserId</c> is non-null — a synthetic id fails the save)
    /// that a human never signs in as: its password is a random hash with no
    /// known plaintext, so the login form cannot reach it even by guessing.
    /// </summary>
    private async Task<Guid> EnsureWebsiteUserAsync(Guid companyId, Guid branchId, CancellationToken ct)
    {
        var existing = await _db.Users.AsNoTracking()
            .FirstOrDefaultAsync(u => u.CompanyId == companyId && !u.IsDeleted && u.Username == ServiceUsername, ct);
        if (existing != null)
        {
            if (!existing.IsActive || existing.DefaultBranchId != branchId)
            {
                var toFix = await _db.Users.FirstAsync(
                    u => u.Id == existing.Id && !u.IsDeleted, ct);
                toFix.IsActive = true;
                toFix.DefaultBranchId = branchId;
                await _db.SaveChangesAsync(ct);
            }
            return existing.Id;
        }

        var role = await _db.Roles.AsNoTracking()
            .FirstOrDefaultAsync(r => r.CompanyId == companyId && !r.IsDeleted && r.Name == ServiceRoleName, ct);
        if (role == null)
        {
            // Deliberately a role with NO permissions: nothing in the request
            // pipeline asks this user for permission (there is no [Authorize]),
            // and if somebody ever did sign in as "website" they would be able
            // to do nothing. DefaultRolesService backfills the explicit
            // no-access rows when the roles screen next opens.
            role = new Role { CompanyId = companyId, Name = ServiceRoleName, IsSystemRole = false };
            _db.Roles.Add(role);
            await _db.SaveChangesAsync(ct);
        }

        var user = new User
        {
            CompanyId = companyId,
            RoleId = role.Id,
            FullName = ServiceFullName,
            Username = ServiceUsername,
            // Real Identity-format hash of a 32-byte random value: no one
            // knows the plaintext, so the stored hash is valid but useless.
            PasswordHash = _passwordHasher.HashPassword(
                new User { Username = ServiceUsername },
                Convert.ToBase64String(RandomNumberGenerator.GetBytes(32))),
            DefaultBranchId = branchId,
            IsActive = true,
        };
        _db.Users.Add(user);
        await _db.SaveChangesAsync(ct);
        return user.Id;
    }

    /// <summary>
    /// Builds the website principal on the CURRENT request. Called only after
    /// the company/branch/service user have been resolved from configuration —
    /// none of it comes from the caller.
    /// </summary>
    private void Impersonate(Guid companyId, Guid branchId, Guid userId)
    {
        var http = HttpContextOrThrow();

        var identity = new ClaimsIdentity(new[]
        {
            new Claim(JwtRegisteredClaimNames.Sub, userId.ToString()),
            new Claim("companyId", companyId.ToString()),
            new Claim("branchId", branchId.ToString()),
            new Claim("typ", "web"),
            new Claim("role", "Web"),
        }, authenticationType: "WebOrders");

        http.User = new ClaimsPrincipal(identity);
        // The branch memo (HttpCurrentUserContext) may already hold a value
        // from an earlier read on this request — clear it so the claims win.
        http.Items.Remove("masterpos.resolvedBranchId");
    }

    // ------------------------------------------------------------------
    // Customer (Party) and tracking code
    // ------------------------------------------------------------------

    /// <summary>Find the customer by PHONE (the one thing that identifies a
    /// repeat caller), else create the minimal Party the POS expects. The
    /// phone given at checkout always wins for delivery — it is the number the
    /// rider calls — so it is snapshotted on the WebOrder row regardless.</summary>
    private async Task<Guid?> ResolveCustomerAsync(
        Guid companyId, Guid branchId, string name, string phone, string? address, CancellationToken ct)
    {
        var existing = await _db.Parties.AsNoTracking()
            .Where(p => p.CompanyId == companyId
                        && !p.IsDeleted
                        && p.Phone == phone
                        && (p.PartyType == PartyType.Customer || p.PartyType == PartyType.Both))
            .OrderByDescending(p => p.IsActive)
            .ThenBy(p => p.CreatedAtUtc)
            .FirstOrDefaultAsync(ct);
        if (existing != null) return existing.Id;

        var created = await _parties.CreateAsync(
            new UpsertPartyRequest(
                PartyType: "Customer",
                Name: name,
                Phone: phone,
                Email: null,
                Address: address,
                VatOrPanNumber: null,
                OpeningBalanceAmount: 0m,
                OpeningBalanceType: "Dr",
                CreditLimit: null,
                IsMember: null,
                Grade: null),
            ct);
        return created.Id;
    }

    private async Task<string> NewTrackingCodeAsync(Guid companyId, CancellationToken ct)
    {
        var buffer = new byte[TrackingCodeLength];
        for (var attempt = 0; attempt < 5; attempt++)
        {
            RandomNumberGenerator.Fill(buffer);
            var code = new string(buffer.Select(b => TrackingAlphabet[b % TrackingAlphabet.Length]).ToArray());

            var taken = await _db.WebOrders.AsNoTracking()
                .AnyAsync(w => w.CompanyId == companyId && w.TrackingCode == code, ct);
            if (!taken) return code;
        }
        // 62^22 keys with 5 draws — this is unreachable in practice; a
        // collision exhaustion would rather fail the order than hand out a
        // code that resolves to somebody else's bill.
        throw new AppException("Could not allocate a tracking code — please try again.");
    }

    // ------------------------------------------------------------------

    private static string BuildOrderNote(CreateWebOrderRequest request, bool isDelivery)
    {
        // The POS open-orders list shows Order.Note, and it does NOT join to
        // Web.Orders — so the human details a cashier needs must live here.
        var parts = new[]
        {
            "WEB ORDER",
            request.CustomerName!.Trim(),
            request.Phone!.Trim(),
            isDelivery ? "Delivery: " + request.Address!.Trim() : "Pickup",
            string.IsNullOrWhiteSpace(request.CustomerNote) ? null : request.CustomerNote.Trim(),
        };
        // Never null: "WEB ORDER" alone already fills the string.
        return Truncate(string.Join(" | ", parts.Where(p => !string.IsNullOrEmpty(p))), MaxNoteLength)!;
    }

    private static string? Truncate(string? value, int max)
    {
        if (string.IsNullOrEmpty(value)) return null;
        return value.Length <= max ? value : value[..max];
    }

    private HttpContext HttpContextOrThrow()
        => _http.HttpContext
           ?? throw new AppException("Online ordering is unavailable — no HTTP request in scope.");
}
