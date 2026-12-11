using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using MasterPOS.Application.Web;
using MasterPOS.Domain.Common;
using MasterPOS.Infrastructure.Persistence;
using MasterPOS.Tests.Testing;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;

namespace MasterPOS.Tests;

/// <summary>
/// Online ordering from the shop's website (aqsa-kitchen) — the two public
/// /api/web routes. The contracts worth pinning:
///
///  1. OFF by default: an install that never configured website ordering
///     answers 404 on both routes (a public write surface must not exist
///     "just in case");
///  2. the shared site key is required (401 otherwise);
///  3. the menu exposes ONLY items the shop published (IsOnlineVisible);
///  4. a successful order becomes a REAL POS bill — open, untyped terminal,
///     priced by the ordinary OrderService path — plus a Web.Order row with an
///     unguessable tracking code, attributed to the website service user, with
///     the customer matched by phone (no duplicate Party per order);
///  5. everything a crafted body can get wrong (empty basket, unpublished
///     item, delivery with no address) is rejected BEFORE anything is written.
/// </summary>
[Collection(ApiCollection.Name)]
public class WebOrderTests
{
    private const string SiteKey = "aqsa-test-site-key";

    private readonly ApiTestFixture _fixture;

    public WebOrderTests(ApiTestFixture fixture) => _fixture = fixture;

    /// <summary>WebOrderOptions is a SINGLETON resolved from configuration at
    /// boot, so every setting must be on the factory before the host starts —
    /// that is what the extra UseSetting parameters are for. Company/Branch are
    /// pinned to the fixture's own so tenant resolution never depends on how
    /// many throwaway companies another test has left in the shared database.
    /// </summary>
    private WebApplicationFactory<Program> EnabledHost() => _fixture.CreateModeHost(
        "OnPrem",
        connectionString: null,
        ("WebOrders:Enabled", "true"),
        ("WebOrders:SiteKey", SiteKey),
        ("WebOrders:CompanyId", _fixture.CompanyId.ToString()),
        ("WebOrders:BranchId", _fixture.BranchId.ToString()),
        // The suite posts from ONE address (TestServer has no peer IP), so the
        // production default of 20 orders/5 min would eventually throttle the
        // run itself. Lift it here rather than weaken the shipped default.
        ("WebOrders:MaxOrdersPerWindow", "1000"));

    private static MasterPosDbContext NewDb() =>
        new(new DbContextOptionsBuilder<MasterPosDbContext>()
            .UseSqlServer(ApiTestFixture.ConnectionString)
            .Options);

    /// <summary>An item the operator has PUBLISHED — created through the same
    /// Masters product API the item form uses (the "show on website" tick), so
    /// this is the real publish path, not a hand-flipped row. It is also IN
    /// STOCK (opening voucher), because a company that forbids negative stock
    /// would otherwise read a fresh product as sold out.</summary>
    private async Task<Guid> CreateOnlineProductAsync(decimal salePrice, bool publish = true)
    {
        var product = await MastersTestHelpers.CreateStockedProductAsync(
            _fixture.AdminClient,
            _fixture.BranchId,
            salePrice: salePrice,
            name: "Web Item",
            isOnlineVisible: publish,
            onlineDescription: publish ? "Straight from the website" : null);

        return product.Id;
    }

    private static CreateWebOrderRequest OrderRequest(
        string siteKey,
        Guid productId,
        decimal quantity = 1,
        string fulfilment = "pickup",
        string? address = null,
        string phone = "9841000000")
        => new(
            SiteKey: siteKey,
            CustomerName: "Website Test Customer",
            Phone: phone,
            Fulfilment: fulfilment,
            Address: address,
            CustomerNote: "no chilli",
            Items: new[] { new WebOrderLineRequest(productId, quantity, null) });

    // ------------------------------------------------------------------
    // Gating
    // ------------------------------------------------------------------

    [Fact]
    public async Task Web_routes_answer_404_when_the_feature_is_not_enabled()
    {
        using var host = _fixture.CreateModeHost("OnPrem");   // no WebOrders section
        var client = host.CreateClient();

        var menu = await client.GetAsync("/api/web/menu");
        Assert.Equal(HttpStatusCode.NotFound, menu.StatusCode);

        var order = await client.PostAsJsonAsync("/api/web/orders",
            OrderRequest(SiteKey, Guid.NewGuid()));
        Assert.Equal(HttpStatusCode.NotFound, order.StatusCode);
    }

    [Fact]
    public async Task Order_without_the_site_key_is_unauthorized()
    {
        using var host = EnabledHost();
        var client = host.CreateClient();

        var response = await client.PostAsJsonAsync("/api/web/orders",
            OrderRequest("not-the-key", Guid.NewGuid()));

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
        // No hint about what the right key is, and no partial write: the key
        // gate runs before anything resolves the tenant.
        var body = await response.Content.ReadAsStringAsync();
        Assert.DoesNotContain(SiteKey, body, StringComparison.OrdinalIgnoreCase);
    }

    // ------------------------------------------------------------------
    // Menu
    // ------------------------------------------------------------------

    [Fact]
    public async Task Menu_returns_only_published_items_with_their_pos_price()
    {
        var published = await CreateOnlineProductAsync(salePrice: 500m);
        var draft = await CreateOnlineProductAsync(salePrice: 750m, publish: false);   // never ticked online

        using var host = EnabledHost();
        var client = host.CreateClient();

        var menu = await client.GetFromJsonAsync<List<WebMenuItemDto>>("/api/web/menu");

        Assert.NotNull(menu);
        Assert.Contains(menu!, m => m.Id == published);
        Assert.DoesNotContain(menu!, m => m.Id == draft);
        Assert.Equal(500m, menu!.Single(m => m.Id == published).Price);
        // The site shows what the operator typed as the dish description.
        Assert.Equal("Straight from the website", menu!.Single(m => m.Id == published).Description);
    }

    // ------------------------------------------------------------------
    // Placing an order
    // ------------------------------------------------------------------

    [Fact]
    public async Task Order_becomes_an_open_pos_bill_with_a_tracking_code()
    {
        var item = await CreateOnlineProductAsync(salePrice: 500m);
        var second = await CreateOnlineProductAsync(salePrice: 200m);
        var phone = ApiTestFixture.Unique("98");

        using var host = EnabledHost();
        var client = host.CreateClient();

        var response = await client.PostAsJsonAsync("/api/web/orders",
            new CreateWebOrderRequest(
                SiteKey: SiteKey,
                CustomerName: "Ram Bahadur",
                Phone: phone,
                Fulfilment: "pickup",
                Address: null,
                CustomerNote: "no chilli",
                Items: new[]
                {
                    new WebOrderLineRequest(item, 2, null),
                    new WebOrderLineRequest(second, 1, "extra napkins"),
                }));

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var body = await response.Content.ReadFromJsonAsync<CreateWebOrderResponse>();
        Assert.NotNull(body);
        Assert.StartsWith("ORD-", body!.OrderNumber);
        Assert.Equal(22, body.TrackingCode.Length);
        Assert.Equal("Takeaway", body.OrderType);
        Assert.True(body.GrandTotal > 0m, "an order must come back priced");
        Assert.Equal("Open", body.Status);

        await using var db = NewDb();
        var order = await db.Orders.AsNoTracking()
            .Include(o => o.Lines)
            .SingleAsync(o => o.OrderNumber == body.OrderNumber && o.CompanyId == _fixture.CompanyId);

        // An ordinary counter bill: open, no money recorded (cash on pickup),
        // no terminal (so no device lock / POS-session gate applies), two lines.
        Assert.Equal(OrderStatus.Open, order.Status);
        Assert.Equal(OrderType.Takeaway, order.OrderType);
        Assert.Null(order.TerminalName);
        Assert.Equal(2, order.Lines.Count);
        Assert.Equal(_fixture.BranchId, order.BranchId);

        // Nothing tendered: the customer pays cash at handover.
        Assert.Equal(0, await db.OrderPayments.AsNoTracking().CountAsync(p => p.OrderId == order.Id));

        // Attributed to the dedicated website service user — a REAL row, so the
        // CashierUserId FK and every AuditTrail row resolve.
        var cashier = await db.Users.AsNoTracking().SingleAsync(u => u.Id == order.CashierUserId);
        Assert.Equal("website", cashier.Username);
        Assert.Equal(_fixture.CompanyId, cashier.CompanyId);

        // The side row: unguessable code, snapshot of what the rider needs,
        // payment still pending (paid by cash at handover).
        var web = await db.WebOrders.AsNoTracking().SingleAsync(w => w.OrderId == order.Id);
        Assert.Equal(body.TrackingCode, web.TrackingCode);
        Assert.Equal(phone, web.Phone);
        Assert.Equal(WebFulfilmentStatus.Received, web.FulfilmentStatus);
        Assert.Equal(WebPaymentStatus.Pending, web.PaymentStatus);
        Assert.Equal(_fixture.CompanyId, web.CompanyId);

        // The customer became a Party exactly once, keyed by phone.
        Assert.NotNull(order.CustomerId);
        var party = await db.Parties.AsNoTracking().SingleAsync(p => p.Id == order.CustomerId);
        Assert.Equal(PartyType.Customer, party.PartyType);
        Assert.Equal(phone, party.Phone);
    }

    [Fact]
    public async Task A_repeat_customer_is_matched_by_phone_instead_of_duplicated()
    {
        var item = await CreateOnlineProductAsync(salePrice: 300m);
        var phone = ApiTestFixture.Unique("97");

        using var host = EnabledHost();
        var client = host.CreateClient();

        for (var i = 0; i < 2; i++)
        {
            var response = await client.PostAsJsonAsync("/api/web/orders",
                OrderRequest(SiteKey, item, phone: phone));
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        }

        await using var db = NewDb();
        var parties = await db.Parties.AsNoTracking()
            .Where(p => p.Phone == phone && p.CompanyId == _fixture.CompanyId && !p.IsDeleted)
            .ToListAsync();

        Assert.Single(parties);
    }

    // ------------------------------------------------------------------
    // What a crafted body must NOT be able to do
    // ------------------------------------------------------------------

    [Fact]
    public async Task An_item_the_shop_never_published_is_rejected()
    {
        var unit = await MastersTestHelpers.CreateUnitAsync(_fixture.AdminClient);
        var draft = await MastersTestHelpers.CreateProductAsync(_fixture.AdminClient, unit.Id, "Unpublished");

        using var host = EnabledHost();
        var client = host.CreateClient();

        var response = await client.PostAsJsonAsync("/api/web/orders",
            OrderRequest(SiteKey, draft.Id));

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        var body = await response.Content.ReadAsStringAsync();
        Assert.Contains("no longer available", body, StringComparison.OrdinalIgnoreCase);

        // Nothing was written: no bill, no side row for an unpublished line.
        await using var db = NewDb();
        var leaked = await db.WebOrders.AsNoTracking()
            .Where(w => w.CompanyId == _fixture.CompanyId)
            .Join(db.OrderLines.AsNoTracking(), w => w.OrderId, l => l.OrderId, (w, l) => l)
            .AnyAsync(l => l.ProductId == draft.Id);
        Assert.False(leaked, "a rejected order must not leave a WebOrder behind");
    }

    [Fact]
    public async Task Delivery_without_an_address_is_rejected()
    {
        var item = await CreateOnlineProductAsync(salePrice: 400m);

        using var host = EnabledHost();
        var client = host.CreateClient();

        var response = await client.PostAsJsonAsync("/api/web/orders",
            OrderRequest(SiteKey, item, fulfilment: "delivery", address: "  "));

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Contains("address", await response.Content.ReadAsStringAsync(), StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task An_empty_basket_is_rejected()
    {
        using var host = EnabledHost();
        var client = host.CreateClient();

        var response = await client.PostAsJsonAsync("/api/web/orders",
            new CreateWebOrderRequest(SiteKey, "Ram", "9841000000", "pickup", null, null, Items: null));

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Contains("basket", await response.Content.ReadAsStringAsync(), StringComparison.OrdinalIgnoreCase);
    }

    // ------------------------------------------------------------------
    // Which tenant? (Cloud = branded host, no org code on a website request)
    // ------------------------------------------------------------------

    /// <summary>A website served from the tenant's own branded host names the
    /// tenant by itself — no org code, no configured CompanyId. This is the
    /// path that must NOT use <c>ResolveAsync</c>: that one answers
    /// "Organisation code is required." when the host carries no tenant,
    /// because demanding the field is the LOGIN form's contract.</summary>
    [Fact]
    public async Task Cloud_menu_resolves_the_tenant_from_a_branded_host()
    {
        if (string.IsNullOrWhiteSpace(_fixture.FixtureOrg))
            return; // OnPrem leg: the resolver ignores hosts by design, so
                    // there is no branded-host contract to pin here.

        var published = await CreateOnlineProductAsync(salePrice: 450m);

        using var host = _fixture.CreateModeHost("Cloud", null,
            ("WebOrders:Enabled", "true"),
            ("WebOrders:SiteKey", SiteKey),
            ("WebOrders:MaxOrdersPerWindow", "1000"));
        var client = host.CreateClient();
        client.DefaultRequestHeaders.Host = _fixture.FixtureOrg + ".mpos.example";

        var menu = await client.GetFromJsonAsync<List<WebMenuItemDto>>("/api/web/menu");

        Assert.NotNull(menu);
        Assert.Contains(menu!, m => m.Id == published);
    }

    /// <summary>An address that names no tenant (bare IP, apex, unknown label)
    /// must degrade to a clean answer — the single-company fallback when there
    /// is one, a clear 400 when there is not — never a 500: the website reads
    /// a 500 as "the kitchen system is down" and stops taking orders.</summary>
    [Fact]
    public async Task An_unresolvable_host_never_500s()
    {
        using var host = _fixture.CreateModeHost("Cloud", null,
            ("WebOrders:Enabled", "true"),
            ("WebOrders:SiteKey", SiteKey),
            ("WebOrders:MaxOrdersPerWindow", "1000"));
        var client = host.CreateClient();
        client.DefaultRequestHeaders.Host = "no-tenant.example";

        var response = await client.GetAsync("/api/web/menu");

        Assert.NotEqual(HttpStatusCode.InternalServerError, response.StatusCode);
        Assert.True(response.StatusCode is HttpStatusCode.OK or HttpStatusCode.BadRequest,
            $"expected 200 or 400, got {(int)response.StatusCode}");
    }

    // ------------------------------------------------------------------
    // Dish pictures (synced from the product master)
    // ------------------------------------------------------------------

    /// <summary>The photo a dish shows on the site is the one the operator
    /// uploaded in the product master — same file, one source of truth. The
    /// POS route for it is [Authorize], so the website needs its own public
    /// route: this pins that it streams real bytes with a sane content type
    /// and a cache header.</summary>
    [Fact]
    public async Task A_published_dish_picture_is_served_to_the_website()
    {
        var item = await CreateOnlineProductAsync(salePrice: 450m);
        await UploadPictureAsync(item, "dish.jpg", "image/jpeg");

        using var host = EnabledHost();
        var client = host.CreateClient();

        var response = await client.GetAsync($"/api/web/products/{item}/image");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("image/jpeg", response.Content.Headers.ContentType?.MediaType);
        Assert.Contains("public", response.Headers.CacheControl?.ToString() ?? string.Empty);
        Assert.True((await response.Content.ReadAsByteArrayAsync()).Length > 0);
    }

    /// <summary>A photo of an item the shop has NOT published must be
    /// unreachable: the id alone may not become a picture oracle.</summary>
    [Fact]
    public async Task An_unpublished_dish_picture_is_not_served()
    {
        var unit = await MastersTestHelpers.CreateUnitAsync(_fixture.AdminClient);
        var draft = await MastersTestHelpers.CreateProductAsync(_fixture.AdminClient, unit.Id, "Hidden Dish");
        await UploadPictureAsync(draft.Id, "secret.jpg", "image/jpeg");

        using var host = EnabledHost();
        var client = host.CreateClient();

        var response = await client.GetAsync($"/api/web/products/{draft.Id}/image");

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }

    [Fact]
    public async Task A_published_dish_without_a_picture_404s()
    {
        var item = await CreateOnlineProductAsync(salePrice: 150m);

        using var host = EnabledHost();
        var client = host.CreateClient();

        var response = await client.GetAsync($"/api/web/products/{item}/image");

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }

    /// <summary>Uploads through the real POS endpoint (multipart), so the test
    /// covers upload → store → public serve, not a hand-placed file.</summary>
    private async Task UploadPictureAsync(Guid productId, string fileName, string contentType)
    {
        var content = new ByteArrayContent(new byte[] { 0xFF, 0xD8, 0xFF, 0xD9 });
        content.Headers.ContentType = new MediaTypeHeaderValue(contentType);
        var form = new MultipartFormDataContent();
        form.Add(content, "file", fileName);

        var response = await _fixture.AdminClient.PutAsync($"/api/masters/products/{productId}/image", form);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }
}
