using System.Net;
using System.Net.Http.Json;
using MasterPOS.Application.Masters;
using MasterPOS.Application.Sales;
using MasterPOS.Application.Web;
using MasterPOS.Domain.Common;
using MasterPOS.Domain.Web;
using MasterPOS.Infrastructure.Persistence;
using MasterPOS.Tests.Testing;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;

namespace MasterPOS.Tests;

/// <summary>
/// Website checkout v2: delivery areas with their own charge, a payment method
/// choice (cash on delivery / Fonepay / eSewa), the customer's tracking view,
/// and the admin panel that drives all of it.
///
/// The pieces worth pinning, in order of how badly they would hurt:
///   1. the FEE is read from the shop's configured area server-side and lands
///      as a real line on the real POS bill (the counter must see it);
///   2. a delivery order without an area, or under the area's minimum, is
///      refused BEFORE anything is written;
///   3. an online provider is only offered when the shop switched it on;
///   4. the tracking code is the only key to an order (wrong code = 404);
///   5. cancelling from the panel cancels the POS bill too — the two systems
///      may never disagree about whether food is coming.
/// </summary>
[Collection(ApiCollection.Name)]
public class WebCheckoutTests
{
    private const string SiteKey = "aqsa-test-site-key";

    private readonly ApiTestFixture _fixture;

    public WebCheckoutTests(ApiTestFixture fixture) => _fixture = fixture;

    private WebApplicationFactory<Program> WebHost() => _fixture.CreateModeHost(
        "OnPrem",
        connectionString: null,
        ("WebOrders:Enabled", "true"),
        ("WebOrders:SiteKey", SiteKey),
        ("WebOrders:CompanyId", _fixture.CompanyId.ToString()),
        ("WebOrders:BranchId", _fixture.BranchId.ToString()),
        ("WebOrders:MaxOrdersPerWindow", "1000"));

    private static MasterPosDbContext NewDb() =>
        new(new DbContextOptionsBuilder<MasterPosDbContext>()
            .UseSqlServer(ApiTestFixture.ConnectionString)
            .Options);

    private async Task<Guid> CreatePublishedProductAsync(decimal salePrice)
    {
        // Stocked as well as published: the test company forbids negative
        // stock, so a product with no ledger row is legitimately "sold out".
        var product = await MastersTestHelpers.CreateStockedProductAsync(
            _fixture.AdminClient, _fixture.BranchId, salePrice: salePrice,
            name: "Web Checkout Item", isOnlineVisible: true);
        return product.Id;
    }

    private async Task<DeliveryZoneDto> CreateZoneAsync(string name, decimal fee, decimal? minOrder = null)
    {
        var response = await _fixture.AdminClient.PostJsonAsync(
            "/api/website/delivery-zones",
            new DeliveryZoneUpsertRequest(Name: name, Area: "Test area", Fee: fee, MinOrder: minOrder));
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return await response.ReadAsAsync<DeliveryZoneDto>();
    }

    private static CreateWebOrderRequest DeliveryOrder(Guid productId, Guid zoneId, decimal quantity = 1)
        => new(
            SiteKey: SiteKey,
            CustomerName: "Delivery Test",
            Phone: ApiTestFixture.Unique("97"),
            Fulfilment: "delivery",
            Address: "Lakeside-6, Pokhara",
            CustomerNote: null,
            Items: new[] { new WebOrderLineRequest(productId, quantity, null) },
            PaymentMethod: "cash",
            DeliveryZoneId: zoneId);

    // ------------------------------------------------------------------
    // Checkout options
    // ------------------------------------------------------------------

    [Fact]
    public async Task Checkout_options_offer_cash_and_hide_providers_the_shop_has_not_configured()
    {
        var zone = await CreateZoneAsync(ApiTestFixture.Unique("Area"), fee: 150m);

        using var host = WebHost();
        var client = host.CreateClient();

        var options = await client.GetFromJsonAsync<CheckoutOptionsDto>("/api/web/checkout-options");

        Assert.NotNull(options);
        Assert.True(options!.DeliveryEnabled, "a configured area must enable delivery");
        Assert.Contains(options.DeliveryZones, z => z.Id == zone.Id && z.Fee == 150m);

        // Cash is always there; both providers are seeded but their QR switch
        // is off by default, so the checkout must NOT offer them yet.
        Assert.True(options.PaymentMethods.Single(m => m.Code == "cash").Enabled);
        Assert.False(options.PaymentMethods.Single(m => m.Code == "fonepay").Enabled);
        Assert.False(options.PaymentMethods.Single(m => m.Code == "esewa").Enabled);
    }

    // ------------------------------------------------------------------
    // The delivery charge
    // ------------------------------------------------------------------

    [Fact]
    public async Task Delivery_charge_is_read_from_the_area_and_lands_as_a_line_on_the_pos_bill()
    {
        var product = await CreatePublishedProductAsync(salePrice: 400m);
        var zone = await CreateZoneAsync(ApiTestFixture.Unique("Area"), fee: 250m);

        using var host = WebHost();
        var client = host.CreateClient();

        var response = await client.PostAsJsonAsync("/api/web/orders", DeliveryOrder(product, zone.Id, quantity: 2));

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var body = await response.ReadAsAsync<CreateWebOrderResponse>();
        Assert.Equal(250m, body.DeliveryFee);

        await using var db = NewDb();
        var order = await db.Orders.AsNoTracking()
            .Include(o => o.Lines).ThenInclude(l => l.Product)
            .SingleAsync(o => o.OrderNumber == body.OrderNumber && o.CompanyId == _fixture.CompanyId);

        // The fee is a REAL bill line named after the area, priced exactly —
        // the counter, the KOT and the journal all see it.
        var feeLine = order.Lines.Single(l => l.UnitPrice == 250m);
        Assert.Equal(1m, feeLine.Quantity);
        Assert.Contains("Delivery", feeLine.Note ?? string.Empty, StringComparison.OrdinalIgnoreCase);
        Assert.Equal("Delivery Charge", feeLine.Product.Name);
        Assert.Equal(250m, feeLine.LineTotalAmount);

        // And the goods line still carries the shelf price.
        Assert.Contains(order.Lines, l => l.UnitPrice == 400m && l.Quantity == 2);

        // The web row snapshots the fee for the tracker/panel.
        var web = await db.WebOrders.AsNoTracking().SingleAsync(w => w.OrderId == order.Id);
        Assert.Equal(250m, web.DeliveryFee);
        Assert.Equal(zone.Id, web.DeliveryZoneId);
    }

    [Fact]
    public async Task Delivery_without_an_area_is_refused()
    {
        var product = await CreatePublishedProductAsync(salePrice: 300m);

        using var host = WebHost();
        var client = host.CreateClient();

        var response = await client.PostAsJsonAsync("/api/web/orders",
            DeliveryOrder(product, zoneId: Guid.Empty));

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Contains("delivery area", await response.Content.ReadAsStringAsync(), StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task A_basket_under_the_areas_minimum_is_refused_before_anything_is_written()
    {
        var product = await CreatePublishedProductAsync(salePrice: 200m);
        var zone = await CreateZoneAsync(ApiTestFixture.Unique("Area"), fee: 100m, minOrder: 500m);

        using var host = WebHost();
        var client = host.CreateClient();

        var response = await client.PostAsJsonAsync("/api/web/orders", DeliveryOrder(product, zone.Id));

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Contains("minimum order", await response.Content.ReadAsStringAsync(), StringComparison.OrdinalIgnoreCase);

        // Nothing written: no bill, no web row for that phone-scoped order.
        await using var db = NewDb();
        Assert.False(await db.WebOrders.AsNoTracking()
            .AnyAsync(w => w.CompanyId == _fixture.CompanyId && w.DeliveryZoneId == zone.Id));
    }

    // ------------------------------------------------------------------
    // Payment method choice
    // ------------------------------------------------------------------

    [Fact]
    public async Task An_unconfigured_or_unknown_payment_method_is_refused()
    {
        var product = await CreatePublishedProductAsync(salePrice: 250m);

        using var host = WebHost();
        var client = host.CreateClient();

        static CreateWebOrderRequest WithMethod(Guid productId, string method) => new(
            SiteKey: SiteKey,
            CustomerName: "Method Test",
            Phone: ApiTestFixture.Unique("96"),
            Fulfilment: "pickup",
            Address: null,
            CustomerNote: null,
            Items: new[] { new WebOrderLineRequest(productId, 1, null) },
            PaymentMethod: method);

        // eSewa exists as a mode but its QR switch is off → not offered.
        var esewa = await client.PostAsJsonAsync("/api/web/orders", WithMethod(product, "esewa"));
        Assert.Equal(HttpStatusCode.BadRequest, esewa.StatusCode);
        Assert.Contains("cash", await esewa.Content.ReadAsStringAsync(), StringComparison.OrdinalIgnoreCase);

        var nonsense = await client.PostAsJsonAsync("/api/web/orders", WithMethod(product, "bitcoin"));
        Assert.Equal(HttpStatusCode.BadRequest, nonsense.StatusCode);
    }

    // ------------------------------------------------------------------
    // Tracking
    // ------------------------------------------------------------------

    [Fact]
    public async Task The_tracking_code_is_the_only_key_to_an_order()
    {
        var product = await CreatePublishedProductAsync(salePrice: 350m);

        using var host = WebHost();
        var client = host.CreateClient();

        var placed = await client.PostAsJsonAsync("/api/web/orders", new CreateWebOrderRequest(
            SiteKey: SiteKey,
            CustomerName: "Tracker Test",
            Phone: ApiTestFixture.Unique("95"),
            Fulfilment: "pickup",
            Address: null,
            CustomerNote: "no chilli",
            Items: new[] { new WebOrderLineRequest(product, 3, null) }));
        Assert.Equal(HttpStatusCode.OK, placed.StatusCode);
        var order = await placed.ReadAsAsync<CreateWebOrderResponse>();

        var tracked = await client.GetFromJsonAsync<OrderTrackingDto>($"/api/web/orders/{order.TrackingCode}");

        Assert.NotNull(tracked);
        Assert.Equal(order.OrderNumber, tracked!.OrderNumber);
        Assert.Equal("cash", tracked.PaymentMethod);
        Assert.Equal("Received", tracked.FulfilmentStatus);
        Assert.Single(tracked.Items);
        Assert.Equal(3, tracked.Items[0].Quantity);

        // A wrong code is a normal customer mistake: 404 with a message, and
        // it must never leak whether SOME code exists.
        var wrong = await client.GetAsync("/api/web/orders/AAAAAAAAAAAAAAAAAAAAAA");
        Assert.Equal(HttpStatusCode.NotFound, wrong.StatusCode);
        Assert.Contains("tracking code", await wrong.Content.ReadAsStringAsync(), StringComparison.OrdinalIgnoreCase);
    }

    // ------------------------------------------------------------------
    // Stock: the menu must never offer what close-bill would refuse
    // ------------------------------------------------------------------

    [Fact]
    public async Task An_out_of_stock_item_is_reported_and_refused()
    {
        // Published but never stocked. This company forbids negative stock
        // (checked), so zero ledger rows legitimately means zero on hand.
        var unit = await MastersTestHelpers.CreateUnitAsync(_fixture.AdminClient);
        var empty = (await MastersTestHelpers.CreateProductAsync(
            _fixture.AdminClient, unit.Id, "Never Stocked", salePrice: 300m, isOnlineVisible: true)).Id;
        var stocked = await CreatePublishedProductAsync(salePrice: 250m);

        using var host = WebHost();
        var client = host.CreateClient();

        var menu = await client.GetFromJsonAsync<List<WebMenuItemDto>>("/api/web/menu");
        Assert.NotNull(menu);
        Assert.True(menu!.Single(m => m.Id == stocked).Available, "a stocked item must be sellable");
        Assert.False(menu.Single(m => m.Id == empty).Available, "an item with no stock must read as sold out");

        var response = await client.PostAsJsonAsync("/api/web/orders", new CreateWebOrderRequest(
            SiteKey: SiteKey,
            CustomerName: "Stock Test",
            Phone: ApiTestFixture.Unique("93"),
            Fulfilment: "pickup",
            Address: null,
            CustomerNote: null,
            Items: new[] { new WebOrderLineRequest(empty, 1, null) }));

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Contains("out of stock", await response.Content.ReadAsStringAsync(), StringComparison.OrdinalIgnoreCase);

        // ...and nothing was written for it.
        await using var db = NewDb();
        Assert.False(await db.WebOrders.AsNoTracking()
            .AnyAsync(w => w.CompanyId == _fixture.CompanyId && w.Phone == null));
    }

    // ------------------------------------------------------------------
    // Money: a bill settled at the counter must read as paid, and a refund
    // must take the money back off the bill.
    // ------------------------------------------------------------------

    [Fact]
    public async Task A_bill_paid_at_the_counter_reads_as_paid_and_can_be_refunded()
    {
        var product = await CreatePublishedProductAsync(salePrice: 200m);

        using var host = WebHost();
        var client = host.CreateClient();

        var placed = await client.PostAsJsonAsync("/api/web/orders", new CreateWebOrderRequest(
            SiteKey: SiteKey,
            CustomerName: "Refund Test",
            Phone: ApiTestFixture.Unique("92"),
            Fulfilment: "pickup",
            Address: null,
            CustomerNote: null,
            Items: new[] { new WebOrderLineRequest(product, 1, null) }));
        Assert.Equal(HttpStatusCode.OK, placed.StatusCode);
        var order = await placed.ReadAsAsync<CreateWebOrderResponse>();

        await using var db = NewDb();
        var bill = await db.Orders.AsNoTracking().SingleAsync(
            o => o.OrderNumber == order.OrderNumber && o.CompanyId == _fixture.CompanyId);
        var web = await db.WebOrders.AsNoTracking().SingleAsync(w => w.TrackingCode == order.TrackingCode);

        // Nothing recorded yet: the panel must refuse rather than "refund"
        // money that was never taken.
        var tooEarly = await _fixture.AdminClient.PostAsync($"/api/website/orders/{web.Id}/refund", null);
        Assert.Equal(HttpStatusCode.BadRequest, tooEarly.StatusCode);

        // The rider/counter collects cash and the cashier records it exactly
        // as they would for any walk-up bill.
        var paid = await _fixture.AdminClient.PostAsJsonAsync(
            $"/api/sales/orders/{bill.Id}/payments",
            new AddPaymentRequest(200m, nameof(PaymentMode.Cash), "Collected on pickup", null, null, null));
        Assert.Equal(HttpStatusCode.OK, paid.StatusCode);

        // The customer's tracker must say Paid now — not the stale "Pending"
        // the website row was written with (nobody tells the website about a
        // counter payment, so it is DERIVED from the bill).
        var tracked = await client.GetFromJsonAsync<OrderTrackingDto>($"/api/web/orders/{order.TrackingCode}");
        Assert.Equal("Paid", tracked!.PaymentStatus);

        // And the panel's refund takes it back off the bill.
        var refunded = await _fixture.AdminClient.PostAsync($"/api/website/orders/{web.Id}/refund", null);
        Assert.Equal(HttpStatusCode.NoContent, refunded.StatusCode);

        await using var db2 = NewDb();
        Assert.Equal(0, await db2.OrderPayments.AsNoTracking()
            .CountAsync(p => p.OrderId == bill.Id && !p.IsDeleted));
        var after = await db2.WebOrders.AsNoTracking().SingleAsync(w => w.Id == web.Id);
        Assert.Equal(WebPaymentStatus.Refunded, after.PaymentStatus);

        // The tracker follows the refund too.
        var trackedAfter = await client.GetFromJsonAsync<OrderTrackingDto>($"/api/web/orders/{order.TrackingCode}");
        Assert.Equal("Refunded", trackedAfter!.PaymentStatus);
    }

    /// <summary>The reconciliation sweep runs on the tracker and the panel, so
    /// it must be impossible for it to break them: a pending attempt whose
    /// provider cannot answer (here: no Fonepay credentials on this company)
    /// is skipped, the order stays Pending, and both reads still work.</summary>
    [Fact]
    public async Task A_payment_that_cannot_be_checked_never_breaks_the_tracker_or_the_panel()
    {
        var product = await CreatePublishedProductAsync(salePrice: 200m);

        using var host = WebHost();
        var client = host.CreateClient();

        var placed = await client.PostAsJsonAsync("/api/web/orders", new CreateWebOrderRequest(
            SiteKey: SiteKey,
            CustomerName: "Sweep Test",
            Phone: ApiTestFixture.Unique("91"),
            Fulfilment: "pickup",
            Address: null,
            CustomerNote: null,
            Items: new[] { new WebOrderLineRequest(product, 1, null) }));
        Assert.Equal(HttpStatusCode.OK, placed.StatusCode);
        var order = await placed.ReadAsAsync<CreateWebOrderResponse>();

        // A pending attempt, BACKDATED so the sweep's 15-second age window
        // picks it up on the very next read.
        Guid attemptId;
        await using (var db = NewDb())
        {
            var web = await db.WebOrders.SingleAsync(
                w => w.TrackingCode == order.TrackingCode && w.CompanyId == _fixture.CompanyId);
            var pending = new PaymentAttempt
            {
                CompanyId = _fixture.CompanyId,
                WebOrderId = web.Id,
                Method = WebPaymentMethod.Fonepay,
                Reference = "TEST" + Guid.NewGuid().ToString("N").Substring(0, 16),
                Amount = order.GrandTotal,
                Status = WebPaymentAttemptStatus.Initiated,
                CreatedAtUtc = DateTime.UtcNow.AddMinutes(-5),
            };
            db.PaymentAttempts.Add(pending);
            await db.SaveChangesAsync();
            attemptId = pending.Id;
        }

        // The tracker still answers, and still says Pending…
        var tracked = await client.GetFromJsonAsync<OrderTrackingDto>($"/api/web/orders/{order.TrackingCode}");
        Assert.Equal("Pending", tracked!.PaymentStatus);

        // …and so does the staff panel.
        var listed = await _fixture.AdminClient.GetFromJsonAsync<List<WebOrderAdminDto>>("/api/website/orders");
        Assert.Contains(listed!, r => r.OrderNumber == order.OrderNumber);

        // Nothing was wrongly settled by the failed check.
        await using var db2 = NewDb();
        var attempt = await db2.PaymentAttempts.AsNoTracking().SingleAsync(a => a.Id == attemptId);
        Assert.Equal(WebPaymentAttemptStatus.Initiated, attempt.Status);
        Assert.Equal(0, await db2.OrderPayments.AsNoTracking()
            .CountAsync(p => !p.IsDeleted && p.PaidByLabel != null && p.PaidByLabel.StartsWith("Website")));
    }

    // ------------------------------------------------------------------
    // Admin panel
    // ------------------------------------------------------------------

    [Fact]
    public async Task Areas_can_be_created_updated_and_deleted_from_the_panel()
    {
        var name = ApiTestFixture.Unique("Area");
        var created = await CreateZoneAsync(name, fee: 120m);

        // Admin routes are authenticated: the panel's client is the signed-in
        // one, not the website's anonymous host.
        var admin = _fixture.AdminClient;

        var listed = await admin.GetFromJsonAsync<List<DeliveryZoneDto>>("/api/website/delivery-zones");
        Assert.Contains(listed!, z => z.Id == created.Id && z.Fee == 120m);

        var updated = await admin.PutAsJsonAsync($"/api/website/delivery-zones/{created.Id}",
            new DeliveryZoneUpsertRequest(Name: name, Area: "Renamed", Fee: 180m, MinOrder: 300m));
        Assert.Equal(HttpStatusCode.OK, updated.StatusCode);
        var updatedBody = await updated.ReadAsAsync<DeliveryZoneDto>();
        Assert.Equal(180m, updatedBody.Fee);
        Assert.Equal(300m, updatedBody.MinOrder);

        // A duplicate name is refused (the DB has a unique index on it too).
        var duplicate = await admin.PostAsJsonAsync("/api/website/delivery-zones",
            new DeliveryZoneUpsertRequest(Name: name, Area: null, Fee: 10m, MinOrder: null));
        Assert.Equal(HttpStatusCode.BadRequest, duplicate.StatusCode);

        var deleted = await admin.DeleteAsync($"/api/website/delivery-zones/{created.Id}");
        Assert.Equal(HttpStatusCode.NoContent, deleted.StatusCode);

        var after = await admin.GetFromJsonAsync<List<DeliveryZoneDto>>("/api/website/delivery-zones");
        Assert.DoesNotContain(after!, z => z.Id == created.Id);
    }

    [Fact]
    public async Task Staff_can_move_a_web_order_and_cancelling_cancels_the_pos_bill_too()
    {
        var product = await CreatePublishedProductAsync(salePrice: 275m);
        var phone = ApiTestFixture.Unique("94");

        using var host = WebHost();
        var client = host.CreateClient();

        var placed = await client.PostAsJsonAsync("/api/web/orders", new CreateWebOrderRequest(
            SiteKey: SiteKey,
            CustomerName: "Status Test",
            Phone: phone,
            Fulfilment: "pickup",
            Address: null,
            CustomerNote: null,
            Items: new[] { new WebOrderLineRequest(product, 1, null) }));
        var order = await placed.ReadAsAsync<CreateWebOrderResponse>();

        await using var db = NewDb();
        var web = await db.WebOrders.AsNoTracking().SingleAsync(
            w => w.TrackingCode == order.TrackingCode && w.CompanyId == _fixture.CompanyId);

        var preparing = await _fixture.AdminClient.PatchAsJsonAsync(
            $"/api/website/orders/{web.Id}/fulfilment",
            new UpdateFulfilmentRequest(Status: "Preparing"));
        Assert.Equal(HttpStatusCode.NoContent, preparing.StatusCode);

        await using var db2 = NewDb();
        var moved = await db2.WebOrders.AsNoTracking().SingleAsync(w => w.Id == web.Id);
        Assert.Equal(WebFulfilmentStatus.Preparing, moved.FulfilmentStatus);
        Assert.NotNull(moved.StatusChangedAtUtc);

        // Cancelling from the panel must cancel the BILL — a website saying
        // "cancelled" while the counter still cooks it is the failure mode.
        var cancelled = await _fixture.AdminClient.PatchAsJsonAsync(
            $"/api/website/orders/{web.Id}/fulfilment",
            new UpdateFulfilmentRequest(Status: "Cancelled", Note: "Customer changed their mind"));
        Assert.Equal(HttpStatusCode.NoContent, cancelled.StatusCode);

        await using var db3 = NewDb();
        var afterCancel = await db3.WebOrders.AsNoTracking().Include(w => w.Order)
            .SingleAsync(w => w.Id == web.Id);
        Assert.Equal(WebFulfilmentStatus.Cancelled, afterCancel.FulfilmentStatus);
        Assert.Equal(OrderStatus.Cancelled, afterCancel.Order.Status);
        Assert.Equal("Customer changed their mind", afterCancel.Order.CancelReason);

        // And the panel lists it with both ladders visible.
        var listed = await _fixture.AdminClient.GetFromJsonAsync<List<WebOrderAdminDto>>("/api/website/orders");
        var row = Assert.Single(listed!, r => r.Id == web.Id);
        Assert.Equal("Cancelled", row.FulfilmentStatus);
        Assert.Equal("cash", row.PaymentMethod);
        Assert.Equal(phone, row.Phone);
    }

    // ------------------------------------------------------------------
    // What the POS is allowed to see
    // ------------------------------------------------------------------

    /// <summary>An online order is written BEFORE the money arrives — the
    /// Fonepay/eSewa PRN has to reference an order that already exists. So it
    /// must stay off the counter's open-orders list until it is paid: an order
    /// placed with Fonepay whose QR was never scanned was showing up at the
    /// till as PartiallyPaid, ready to be cooked. Cash is collected on
    /// delivery and must appear straight away, and a bill with money already
    /// against it can never be hidden from the people holding it.</summary>
    [Fact]
    public async Task An_unpaid_online_order_stays_off_the_pos_until_the_money_arrives()
    {
        var product = await CreatePublishedProductAsync(salePrice: 350m);

        using var host = WebHost();
        var client = host.CreateClient();

        var placed = await client.PostAsJsonAsync("/api/web/orders", new CreateWebOrderRequest(
            SiteKey: SiteKey,
            CustomerName: "Hidden Until Paid",
            Phone: ApiTestFixture.Unique("95"),
            Fulfilment: "pickup",
            Address: null,
            CustomerNote: null,
            Items: new[] { new WebOrderLineRequest(product, 1, null) },
            PaymentMethod: "cash"));
        Assert.Equal(HttpStatusCode.OK, placed.StatusCode);
        var body = await placed.ReadAsAsync<CreateWebOrderResponse>();

        Guid orderId;
        await using (var db = NewDb())
        {
            var order = await db.Orders.SingleAsync(o => o.OrderNumber == body.OrderNumber);
            orderId = order.Id;

            // The shop offered CASH, so the order is placed outright. Relabel
            // it as the Fonepay order the till would have got instead —
            // Fonepay is seeded OFF in the test company (pinned above), so a
            // real one cannot be placed here, but the WebOrder row is exactly
            // what the POS filter reads.
            var web = await db.WebOrders.SingleAsync(w => w.TrackingCode == body.TrackingCode);
            web.PaymentMethod = WebPaymentMethod.Fonepay;
            await db.SaveChangesAsync();
        }

        // 1. Awaiting payment -> invisible at the counter.
        var open = await _fixture.AdminClient.GetFromJsonAsync<List<OrderDto>>("/api/sales/orders");
        Assert.DoesNotContain(open!, o => o.OrderNumber == body.OrderNumber);

        // 2. The website's own status says Paid -> visible.
        await using (var db = NewDb())
        {
            var web = await db.WebOrders.SingleAsync(w => w.TrackingCode == body.TrackingCode);
            web.PaymentStatus = WebPaymentStatus.Paid;
            await db.SaveChangesAsync();
        }
        open = await _fixture.AdminClient.GetFromJsonAsync<List<OrderDto>>("/api/sales/orders");
        Assert.Contains(open!, o => o.OrderNumber == body.OrderNumber);

        // 3. Still awaiting ONLINE payment, but the counter has tendered money
        //    against the bill (settled as cash at the till) -> visible too.
        decimal grandTotal;
        await using (var db = NewDb())
        {
            var web = await db.WebOrders.SingleAsync(w => w.TrackingCode == body.TrackingCode);
            web.PaymentStatus = WebPaymentStatus.Pending;
            var order = await db.Orders.SingleAsync(o => o.Id == orderId);
            grandTotal = order.GrandTotalAmount;
            await db.SaveChangesAsync();
        }
        open = await _fixture.AdminClient.GetFromJsonAsync<List<OrderDto>>("/api/sales/orders");
        Assert.DoesNotContain(open!, o => o.OrderNumber == body.OrderNumber);

        var paid = await _fixture.AdminClient.PostJsonAsync($"/api/sales/orders/{orderId}/payments",
            new AddPaymentRequest(grandTotal, "Cash", null, null, null, null));
        Assert.Equal(HttpStatusCode.OK, paid.StatusCode);

        open = await _fixture.AdminClient.GetFromJsonAsync<List<OrderDto>>("/api/sales/orders");
        Assert.Contains(open!, o => o.OrderNumber == body.OrderNumber);
    }

    // ------------------------------------------------------------------
    // Who the customer IS
    // ------------------------------------------------------------------

    /// <summary>Checkout asks for a name and uses the phone only to find the
    /// repeat caller. Matching by phone and then displaying the MATCHED
    /// record's name put "Sameer" on a card the customer had just signed
    /// "Rabin Paudel" on: Sales.Orders has no name column of its own, so
    /// Party.Name is the only thing the POS can show, and the name typed at
    /// checkout is the customer's own account of who they are — it wins.</summary>
    [Fact]
    public async Task The_name_typed_at_checkout_overwrites_the_phone_matched_partys_name()
    {
        var phone = ApiTestFixture.Unique("94");
        var created = await _fixture.AdminClient.PostJsonAsync("/api/masters/parties",
            new UpsertPartyRequest(
                PartyType: "Customer",
                Name: "Original Name",
                Phone: phone,
                Email: null,
                Address: null,
                VatOrPanNumber: null,
                OpeningBalanceAmount: 0,
                OpeningBalanceType: "Dr",
                CreditLimit: null,
                IsMember: null,
                Grade: null));
        Assert.Equal(HttpStatusCode.OK, created.StatusCode);

        var product = await CreatePublishedProductAsync(salePrice: 150m);

        using var host = WebHost();
        var client = host.CreateClient();

        var placed = await client.PostAsJsonAsync("/api/web/orders", new CreateWebOrderRequest(
            SiteKey: SiteKey,
            CustomerName: "Typed Name",
            Phone: phone,
            Fulfilment: "pickup",
            Address: null,
            CustomerNote: null,
            Items: new[] { new WebOrderLineRequest(product, 1, null) },
            PaymentMethod: "cash"));
        Assert.Equal(HttpStatusCode.OK, placed.StatusCode);

        await using var db = NewDb();
        var party = await db.Parties.SingleAsync(p => p.Phone == phone);
        Assert.Equal("Typed Name", party.Name);
    }
}
