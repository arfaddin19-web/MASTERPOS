using System.Net;
using System.Net.Http.Headers;
using MasterPOS.Application.Auth;
using MasterPOS.Application.Hotel;
using MasterPOS.Application.Masters;
using MasterPOS.Application.Sales;
using MasterPOS.Application.Setup;
using MasterPOS.Infrastructure.Persistence;
using MasterPOS.Tests.Testing;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;

namespace MasterPOS.Tests;

/// <summary>
/// Report coverage for guest-folio charges (review F6 / Round-1 1.7 / Round-2
/// R2.6): Laundry / Service / Other / manual-Restaurant charges posted on a
/// guest's bill used to appear in NO report — the VAT summary and Revenue by
/// Department both under-reported, which is an IRD-filing risk. Pinned here:
///
/// <list type="bullet">
/// <item>manual folio charges show up as their own "(folio)" department rows
/// with VAT at the company rate, and flow into the VAT summary's
/// <c>FolioNet</c>/<c>FolioVat</c> and both totals;</item>
/// <item>a POS "Charge to room" sale is counted EXACTLY ONCE — as the
/// Restaurant &amp; Bar POS sale it already was, never again as a folio
/// charge (the double-count trap: <c>FolioCharges.SourceOrderId</c> mirrors
/// the order, it is not new revenue);</item>
/// <item>room revenue stays on the Rooms row (accrued from reservations) —
/// audit-posted Room charges are excluded from the folio rows.</item>
/// </list>
///
/// <para><b>Why its own database:</b> report figures are company-wide state;
/// on the shared fixture database these assertions would drift with every
/// other test's leftover charges. Each test provisions its own company on a
/// throwaway database and drops it afterwards, exactly like
/// <c>HotelNightAuditReopenTests</c>.</para>
/// </summary>
[Collection(ApiCollection.Name)]
public class HotelReportCoverageTests : IDisposable
{
    private readonly ApiTestFixture _fixture;
    private readonly string _dbName;
    private readonly string _tag;
    private WebApplicationFactory<Program>? _host;

    public HotelReportCoverageTests(ApiTestFixture fixture)
    {
        _fixture = fixture;
        _tag = Guid.NewGuid().ToString("N")[..8];
        _dbName = $"MasterPOSTests_HRep_{_tag}";
    }

    /// <summary>Same server as the fixture, different (fresh) database —
    /// Pooling=false so no pooled connection survives to block the DROP in
    /// Dispose.</summary>
    private string FreshConnectionString()
    {
        var builder = new Microsoft.Data.SqlClient.SqlConnectionStringBuilder(
            ApiTestFixture.ConnectionString)
        {
            InitialCatalog = _dbName,
            Pooling = false,
        };
        return builder.ConnectionString;
    }

    /// <summary>A brand-new company (first-run wizard) on the throwaway
    /// database, returning an authenticated admin client.</summary>
    private async Task<HttpClient> NewCompanyAsync()
    {
        var connectionString = FreshConnectionString();

        var schemaOptions = new DbContextOptionsBuilder<MasterPosDbContext>()
            .UseSqlServer(connectionString)
            .Options;
        using (var schemaDb = new MasterPosDbContext(schemaOptions))
        {
            await ApiTestFixture.EnsureSchemaAsync(schemaDb);
        }

        _host = _fixture.CreateModeHost("OnPrem", connectionString);
        var client = _host.CreateClient();

        var username = $"rep{_tag}";
        var setupResponse = await client.PostJsonAsync("/api/setup", new SetupCompanyRequest(
            CompanyName: $"Hotel Reports {_tag}",
            RegisteredName: null,
            BusinessType: "Cafe",
            PanNumber: null,
            TaxRegistrationType: "Vat",
            VatRegistrationNumber: null,
            VatRatePercent: 13,
            PayrollEnabled: false,
            TdsEnabled: true,
            BillingEnabled: true,
            BillPrintingEnabled: true,
            BranchName: "Main Branch",
            City: null,
            Address: null,
            Phone: null,
            PaymentModes: null,
            Printers: null,
            AdminFullName: "Reports Owner",
            AdminUsername: username,
            AdminPassword: "RepPass!123",
            AdminEmail: null));
        Assert.Equal(HttpStatusCode.OK, setupResponse.StatusCode);

        var login = await client.PostJsonAsync("/api/auth/login", new { username, password = "RepPass!123" });
        Assert.Equal(HttpStatusCode.OK, login.StatusCode);
        var session = await login.ReadAsAsync<LoginResponse>();

        var admin = _host.CreateClient();
        admin.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", session.AccessToken);
        return admin;
    }

    /// <summary>An in-house guest on an empty folio the test owns —
    /// nightly rate 1000 so the Rooms row is a known number.</summary>
    private async Task<(Guid StayId, Guid FolioId)> CheckInAsync(HttpClient client)
    {
        var roomType = await (await client.PostJsonAsync("/api/hotel/room-types", new
        {
            name = "Report Type",
            shortCode = (string?)null,
            bedType = "Double",
            maxAdults = (byte)2,
            maxChildren = (byte)1,
            extraBedAllowed = false,
            isActive = true,
            amenityIds = Array.Empty<Guid>(),
        })).ReadAsAsync<RoomTypeDto>();

        var room = await (await client.PostJsonAsync("/api/hotel/rooms", new
        {
            roomNumber = "RP-101",
            roomTypeId = roomType.Id,
            isSmoking = false,
            isActive = true,
        })).ReadAsAsync<RoomDto>();

        var guest = await (await client.PostJsonAsync("/api/hotel/guests", new
        {
            guestName = "Report Guest",
            phone = "9800000031",
            isVip = false,
            isDoNotRent = false,
            loyaltyPoints = 0,
            isActive = true,
        })).ReadAsAsync<GuestDto>();

        var stay = await (await client.PostJsonAsync("/api/hotel/front-desk/check-in", new
        {
            roomId = room.Id,
            guestId = guest.Id,
            expectedCheckOut = DateOnly.FromDateTime(DateTime.Today.AddDays(2)).ToString("yyyy-MM-dd"),
            nightlyRate = 1000m,
        })).ReadAsAsync<RoomStayDto>();

        var folio = await client.GetJsonAsync<FolioDto>($"/api/hotel/folios/stay/{stay.Id}");
        Assert.Equal(0m, folio!.TotalCharges);
        return (stay.Id, folio.Id);
    }

    /// <summary>A two-day range that always brackets "now" regardless of the
    /// UTC/Nepal day boundary (charges stamp PostedAtUtc).</summary>
    private static string RangeFrom => DateOnly.FromDateTime(DateTime.Today.AddDays(-1)).ToString("yyyy-MM-dd");
    private static string RangeTo => DateOnly.FromDateTime(DateTime.Today).ToString("yyyy-MM-dd");

    /// <summary>A Confirmed booking arriving TODAY for 2 nights at 1000/night —
    /// the ONLY source of the Rooms row (room revenue accrues from
    /// reservations, not from walk-in stays), so the report must show exactly
    /// 1000 for the range (1 night overlaps it).</summary>
    private async Task NewBookingAsync(HttpClient client)
    {
        var roomType = await (await client.PostJsonAsync("/api/hotel/room-types", new
        {
            name = "Booking Type",
            shortCode = (string?)null,
            bedType = "Double",
            maxAdults = (byte)2,
            maxChildren = (byte)1,
            extraBedAllowed = false,
            isActive = true,
            amenityIds = Array.Empty<Guid>(),
        })).ReadAsAsync<RoomTypeDto>();

        var guest = await (await client.PostJsonAsync("/api/hotel/guests", new
        {
            guestName = "Booking Guest",
            phone = "9800000041",
            isVip = false,
            isDoNotRent = false,
            loyaltyPoints = 0,
            isActive = true,
        })).ReadAsAsync<GuestDto>();

        var booking = await (await client.PostJsonAsync("/api/hotel/reservations", new
        {
            guestId = guest.Id,
            arrivalDate = DateOnly.FromDateTime(DateTime.Today).ToString("yyyy-MM-dd"),
            departureDate = DateOnly.FromDateTime(DateTime.Today.AddDays(2)).ToString("yyyy-MM-dd"),
            adults = 2,
            children = 0,
            source = "Phone",
            status = "Confirmed",
            advanceAmount = 0m,
            rooms = new[] { new { roomTypeId = roomType.Id, nightlyRate = 1000m } },
        })).ReadAsAsync<ReservationDto>();
        Assert.Equal("Confirmed", booking.Status);
    }

    /// <summary>A Service product the POS can sell. A fresh company has
    /// <c>AutoGenerateItemCode</c> on, which REQUIRES a product group
    /// (<c>ProductService.ResolveItemCodeAsync</c> throws without one) — the
    /// shared fixture company has it off, which is why the plain helper works
    /// there and not here.</summary>
    private async Task<ProductDto> CreateReportProductAsync(HttpClient client, Guid unitId)
    {
        var group = await (await client.PostJsonAsync("/api/masters/groups",
            new { name = ApiTestFixture.Unique("Report Group") })).ReadAsAsync<ProductGroupDto>();

        return await (await client.PostJsonAsync("/api/masters/products", new UpsertProductRequest(
            Name: ApiTestFixture.Unique("Report Service"),
            ItemCode: ApiTestFixture.Unique("I"),
            ProductType: "Service",
            CategoryId: null,
            GroupId: group.Id,
            UnitId: unitId,
            DefaultWarehouseId: null,
            Barcode: null,
            PurchasePrice: 100m,
            SalePrice: 150m,
            IsVatApplicable: true,
            ReorderLevel: 0m,
            KotStation: null,
            PrepTimeMinutes: null,
            TrackInPos: true,
            IsActive: true,
            IsRecipe: false,
            UnitConversions: Array.Empty<UpsertProductUnitConversion>(),
            IsOnlineVisible: false,
            OnlineDescription: null))).ReadAsAsync<ProductDto>();
    }

    [Fact]
    public async Task Manual_folio_charges_appear_as_their_own_department_and_in_the_vat_summary()
    {
        var client = await NewCompanyAsync();
        var (_, folioId) = await CheckInAsync(client);
        await NewBookingAsync(client); // the Rooms row's only source

        var laundry = await client.PostJsonAsync($"/api/hotel/folios/{folioId}/charges",
            new { chargeType = "Laundry", description = "Laundry - suits", quantity = 1, unitPrice = 1000m });
        Assert.Equal(HttpStatusCode.OK, laundry.StatusCode);
        var service = await client.PostJsonAsync($"/api/hotel/folios/{folioId}/charges",
            new { chargeType = "Service", description = "Airport transfer", quantity = 1, unitPrice = 500m });
        Assert.Equal(HttpStatusCode.OK, service.StatusCode);

        var revenue = await client.GetJsonAsync<RevenueDepartmentReportDto>(
            $"/api/hotel/reports/revenue-department?from={RangeFrom}&to={RangeTo}");

        var laundryRow = revenue.Rows.Single(r => r.Department == "Laundry (folio)");
        Assert.Equal(1000m, laundryRow.NetRevenue);
        Assert.Equal(130m, laundryRow.Vat);           // 13% — same convention as Rooms
        Assert.Equal(1130m, laundryRow.GrossRevenue);

        var serviceRow = revenue.Rows.Single(r => r.Department == "Service (folio)");
        Assert.Equal(500m, serviceRow.NetRevenue);
        Assert.Equal(65m, serviceRow.Vat);

        // Room revenue still comes from reservations (1 night x 1000 in range)
        // — the folio rows must not swallow it.
        var roomsRow = revenue.Rows.Single(r => r.Department == "Rooms");
        Assert.Equal(1000m, roomsRow.NetRevenue);

        // Totals now include the folio money (1000 room + 1500 folio, no POS).
        Assert.Equal(2500m, revenue.TotalNetRevenue);
        Assert.Equal(325m, revenue.TotalVat);         // 130 + 195

        var vat = await client.GetJsonAsync<HotelVatSummaryDto>(
            $"/api/hotel/reports/vat-summary?from={RangeFrom}&to={RangeTo}");
        Assert.Equal(1500m, vat.FolioNet);
        Assert.Equal(195m, vat.FolioVat);
        Assert.Equal(1000m, vat.RoomNet);
        Assert.Equal(0m, vat.RestaurantNet);
        Assert.Equal(2500m, vat.TotalNet);
        Assert.Equal(325m, vat.TotalVat);
    }

    [Fact]
    public async Task A_pos_room_charge_is_counted_once_as_restaurant_sales_never_again_as_folio_charges()
    {
        var client = await NewCompanyAsync();
        var (stayId, folioId) = await CheckInAsync(client);

        // A real POS sale tendered to the room — the folio charge it creates
        // carries SourceOrderId: it is the MIRROR of the sale, not new revenue.
        var unit = await MastersTestHelpers.CreateUnitAsync(client);
        var product = await CreateReportProductAsync(client, unit.Id);
        var order = await (await client.PostJsonAsync("/api/sales/orders",
            new CreateOrderRequest("Takeaway", null, null, null))).ReadAsAsync<OrderDto>();
        await client.PostJsonAsync($"/api/sales/orders/{order.Id}/lines",
            new AddOrderLineRequest(product.Id, 1, null));
        var current = await client.GetJsonAsync<OrderDto>($"/api/sales/orders/{order.Id}");
        Assert.NotNull(current);
        Assert.True(current!.GrandTotalAmount > 0);

        var payment = await client.PostJsonAsync($"/api/sales/orders/{order.Id}/payments",
            new AddPaymentRequest(current.GrandTotalAmount, "RoomCharge", null, null, null, null, RoomStayId: stayId));
        Assert.Equal(HttpStatusCode.OK, payment.StatusCode);
        var closed = await (await client.PostJsonAsync($"/api/sales/orders/{order.Id}/close-bill",
            new { billType = "Vat" })).ReadAsAsync<OrderDto>();
        Assert.Equal("Paid", closed.Status);

        // The folio really does carry the POS-linked charge…
        var folio = await client.GetJsonAsync<FolioDto>($"/api/hotel/folios/stay/{stayId}");
        Assert.Contains(folio!.Charges, c => c.SourceOrderId == order.Id);

        // …and the reports count it exactly once, as the POS sale.
        var revenue = await client.GetJsonAsync<RevenueDepartmentReportDto>(
            $"/api/hotel/reports/revenue-department?from={RangeFrom}&to={RangeTo}");
        var restaurant = revenue.Rows.Single(r => r.Department == "Restaurant & Bar");
        Assert.True(restaurant.NetRevenue > 0, "the POS sale must land in Restaurant & Bar");
        Assert.False(revenue.Rows.Any(r => r.Department.Contains("(folio)")),
            "a POS-linked charge must never reappear as a folio row");

        var vat = await client.GetJsonAsync<HotelVatSummaryDto>(
            $"/api/hotel/reports/vat-summary?from={RangeFrom}&to={RangeTo}");
        Assert.Equal(0m, vat.FolioNet);
        Assert.Equal(restaurant.NetRevenue, vat.RestaurantNet);
        Assert.Equal(vat.RoomNet + vat.RestaurantNet + vat.FolioNet, vat.TotalNet);
        Assert.Equal(vat.RoomVat + vat.RestaurantVat + vat.FolioVat, vat.TotalVat);
    }

    [Fact]
    public async Task The_foreign_register_filters_to_guests_who_stayed_in_the_range()
    {
        var client = await NewCompanyAsync();

        // A passport-carrying guest who checks in today (own DB, so this is
        // the only guest on file — the register must be exactly them in range
        // and exactly nobody outside it).
        var roomType = await (await client.PostJsonAsync("/api/hotel/room-types", new
        {
            name = "Register Type",
            shortCode = (string?)null,
            bedType = "Double",
            maxAdults = (byte)2,
            maxChildren = (byte)1,
            extraBedAllowed = false,
            isActive = true,
            amenityIds = Array.Empty<Guid>(),
        })).ReadAsAsync<RoomTypeDto>();
        var room = await (await client.PostJsonAsync("/api/hotel/rooms", new
        {
            roomNumber = "RG-101",
            roomTypeId = roomType.Id,
            isSmoking = false,
            isActive = true,
        })).ReadAsAsync<RoomDto>();
        var guest = await (await client.PostJsonAsync("/api/hotel/guests", new
        {
            guestName = "Register Guest",
            phone = "9800000071",
            idType = "Passport",
            idNumber = "AB123456",
            isVip = false,
            isDoNotRent = false,
            loyaltyPoints = 0,
            isActive = true,
        })).ReadAsAsync<GuestDto>();
        var stay = await (await client.PostJsonAsync("/api/hotel/front-desk/check-in", new
        {
            roomId = room.Id,
            guestId = guest.Id,
            expectedCheckOut = DateOnly.FromDateTime(DateTime.Today.AddDays(1)).ToString("yyyy-MM-dd"),
            nightlyRate = 1000m,
        })).ReadAsAsync<RoomStayDto>();
        Assert.Equal("InHouse", stay.Status);

        var yesterday = DateOnly.FromDateTime(DateTime.Today.AddDays(-1)).ToString("yyyy-MM-dd");
        var today = DateOnly.FromDateTime(DateTime.Today).ToString("yyyy-MM-dd");
        var inRange = await client.GetJsonAsync<List<ForeignGuestRowDto>>(
            $"/api/hotel/reports/foreign-guests?from={yesterday}&to={today}");
        var listed = Assert.Single(inRange);
        Assert.Equal("Register Guest", listed.GuestName);
        Assert.Equal("AB123456", listed.IdNumber);

        // A period the stay does not touch: nobody (the standing list is gone
        // once a range is given — review F15D).
        var futureFrom = DateOnly.FromDateTime(DateTime.Today.AddDays(10)).ToString("yyyy-MM-dd");
        var futureTo = DateOnly.FromDateTime(DateTime.Today.AddDays(11)).ToString("yyyy-MM-dd");
        var outOfRange = await client.GetJsonAsync<List<ForeignGuestRowDto>>(
            $"/api/hotel/reports/foreign-guests?from={futureFrom}&to={futureTo}");
        Assert.Empty(outOfRange);

        // No range at all keeps the standing list of everyone on file.
        var standing = await client.GetJsonAsync<List<ForeignGuestRowDto>>(
            "/api/hotel/reports/foreign-guests");
        Assert.Contains(standing, g => g.GuestName == "Register Guest");
    }

    public void Dispose()
    {
        _host?.Dispose();

        var master = new Microsoft.Data.SqlClient.SqlConnectionStringBuilder(FreshConnectionString())
        {
            InitialCatalog = "master",
        }.ConnectionString;

        using var conn = new Microsoft.Data.SqlClient.SqlConnection(master);
        conn.Open();
        using var cmd = conn.CreateCommand();
        cmd.CommandText =
            $"IF DB_ID(N'{_dbName}') IS NOT NULL " +
            $"BEGIN ALTER DATABASE [{_dbName}] SET SINGLE_USER WITH ROLLBACK IMMEDIATE; " +
            $"DROP DATABASE [{_dbName}]; END";
        try { cmd.ExecuteNonQuery(); }
        catch (Microsoft.Data.SqlClient.SqlException) { /* already gone */ }
    }
}
