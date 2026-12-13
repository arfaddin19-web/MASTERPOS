using System.Net;
using System.Net.Http.Headers;
using MasterPOS.Application.Auth;
using MasterPOS.Application.Hotel;
using MasterPOS.Application.Setup;
using MasterPOS.Application.Settings;
using MasterPOS.Infrastructure.Persistence;
using MasterPOS.Tests.Testing;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;

namespace MasterPOS.Tests;

/// <summary>
/// Hotel billing completeness (section-3 slice 2): a company-level service
/// charge and a minibar check at check-out.
///
/// Pinned here:
/// <list type="bullet">
/// <item>The settings round-trip through Settings → Business Profile.</item>
/// <item>The service charge is POSTED as a real line at settle, and the
/// BALANCE the guest sees BEFORE settling already includes it (the projected
/// adjustment drops to 0 once the line exists) — so the tender cap, the
/// balance guard and the printed bill can never disagree.</item>
/// <item>The minibar gate refuses a settle without the confirmation, and
/// accepts it with one.</item>
/// </list>
/// Each test provisions its own company on a throwaway database: the settings
/// are COMPANY-wide, so sharing the fixture database would leak a 10% service
/// charge into every other test's folio.
/// </summary>
[Collection(ApiCollection.Name)]
public class HotelBillingSettingsTests : IDisposable
{
    private readonly ApiTestFixture _fixture;
    private readonly string _dbName;
    private readonly string _tag;
    private WebApplicationFactory<Program>? _host;

    public HotelBillingSettingsTests(ApiTestFixture fixture)
    {
        _fixture = fixture;
        _tag = Guid.NewGuid().ToString("N")[..8];
        _dbName = $"MasterPOSTests_HBill_{_tag}";
    }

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

        var username = $"bill{_tag}";
        var setupResponse = await client.PostJsonAsync("/api/setup", new SetupCompanyRequest(
            CompanyName: $"Hotel Billing {_tag}",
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
            AdminFullName: "Billing Owner",
            AdminUsername: username,
            AdminPassword: "BillPass!123",
            AdminEmail: null));
        Assert.Equal(HttpStatusCode.OK, setupResponse.StatusCode);

        var login = await client.PostJsonAsync("/api/auth/login", new { username, password = "BillPass!123" });
        Assert.Equal(HttpStatusCode.OK, login.StatusCode);
        var session = await login.ReadAsAsync<LoginResponse>();

        var admin = _host.CreateClient();
        admin.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", session.AccessToken);
        return admin;
    }

    /// <summary>Saves the two hotel-billing settings through the real
    /// Settings → Business Profile round-trip (GET → PUT → GET).</summary>
    private async Task<CompanyProfileDto> SaveBillingSettingsAsync(HttpClient client, decimal serviceChargePercent, bool minibarCheckRequired)
    {
        var p = await client.GetJsonAsync<CompanyProfileDto>("/api/settings/company-profile");
        var updated = await (await client.PutJsonAsync("/api/settings/company-profile", new UpdateCompanyProfileRequest(
            p.CompanyName,
            p.BusinessType,
            p.TaxRegistrationType,
            p.VatRegistrationNumber,
            p.VatRatePercent,
            p.PayrollEnabled,
            p.AutoGenerateItemCode,
            p.RegisteredName,
            p.PanNumber,
            p.TdsEnabled,
            p.BillingEnabled,
            p.BillPrintingEnabled,
            p.BranchName,
            p.City,
            p.Address,
            p.Phone,
            PanBillEnabled: p.PanBillEnabled,
            HasBranches: p.HasBranches,
            CbmsEnabled: p.CbmsEnabled,
            CbmsSellerPan: p.CbmsSellerPan,
            CbmsUsername: p.CbmsUsername,
            CbmsPassword: null,
            AllowNegativeStock: p.AllowNegativeStock,
            KitchenDisplayEnabled: p.KitchenDisplayEnabled,
            ServiceChargePercent: serviceChargePercent,
            MinibarCheckRequired: minibarCheckRequired))).ReadAsAsync<CompanyProfileDto>();
        Assert.Equal(serviceChargePercent, updated.ServiceChargePercent);
        Assert.Equal(minibarCheckRequired, updated.MinibarCheckRequired);
        return updated;
    }

    /// <summary>An in-house guest on an empty folio the test owns.</summary>
    private async Task<(Guid StayId, Guid FolioId)> CheckInAsync(HttpClient client)
    {
        var roomType = await (await client.PostJsonAsync("/api/hotel/room-types", new
        {
            name = $"Bill Type {_tag}",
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
            roomNumber = $"BL-{_tag}",
            roomTypeId = roomType.Id,
            isSmoking = false,
            isActive = true,
        })).ReadAsAsync<RoomDto>();

        var guest = await (await client.PostJsonAsync("/api/hotel/guests", new
        {
            guestName = $"Billing Guest {_tag}",
            phone = "9800000091",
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
            nightlyRate = 0m,
        })).ReadAsAsync<RoomStayDto>();

        var folio = await client.GetJsonAsync<FolioDto>($"/api/hotel/folios/stay/{stay.Id}");
        Assert.Equal(0m, folio!.TotalCharges);
        return (stay.Id, folio.Id);
    }

    [Fact]
    public async Task Service_charge_is_visible_before_settle_and_posted_as_a_line_at_settle()
    {
        var client = await NewCompanyAsync();
        await SaveBillingSettingsAsync(client, serviceChargePercent: 10m, minibarCheckRequired: false);

        var (_, folioId) = await CheckInAsync(client);
        var posted = await client.PostJsonAsync($"/api/hotel/folios/{folioId}/charges",
            new { chargeType = "Restaurant", description = "Room service", quantity = 1, unitPrice = 1000m });
        Assert.Equal(HttpStatusCode.OK, posted.StatusCode);

        // BEFORE settling: the balance already includes the 10% (the guest is
        // told the true amount due), but no line exists yet.
        var before = await client.GetJsonAsync<FolioDto>($"/api/hotel/folios/{folioId}");
        Assert.Equal(10m, before!.ServiceChargePercent);
        Assert.Equal(100m, before.ServiceChargeAdjustment);
        Assert.Equal(1100m, before.Balance);
        Assert.Equal(1100m, before.TotalCharges);
        Assert.DoesNotContain(before.Charges, c => c.Description.StartsWith("Service charge ("));

        // Settling with only the raw charge is refused — the service charge
        // is part of what is owed.
        var short1 = await client.PostJsonAsync($"/api/hotel/folios/{folioId}/settle",
            new { paymentMode = "Cash", amount = 1000m });
        Assert.Equal(HttpStatusCode.BadRequest, short1.StatusCode);
        Assert.Contains("Balance of 100.00", await short1.Content.ReadAsStringAsync(), StringComparison.OrdinalIgnoreCase);

        // The full amount settles; the real line lands; everything nets to 0.
        var settle = await client.PostJsonAsync($"/api/hotel/folios/{folioId}/settle",
            new { paymentMode = "Cash", amount = 1100m, minibarChecked = false });
        Assert.Equal(HttpStatusCode.OK, settle.StatusCode);

        var after = await client.GetJsonAsync<FolioDto>($"/api/hotel/folios/{folioId}");
        Assert.Equal("Settled", after!.Status);
        var serviceLine = Assert.Single(after.Charges, c => c.Description == "Service charge (10%)");
        Assert.Equal(100m, serviceLine.Amount);
        Assert.Equal(0m, after.ServiceChargeAdjustment); // line exists → nothing pending
        Assert.Equal(0m, after.Balance);
        Assert.Equal(1100m, after.PaymentsTotal);
    }

    [Fact]
    public async Task Minibar_check_gates_the_settle()
    {
        var client = await NewCompanyAsync();
        await SaveBillingSettingsAsync(client, serviceChargePercent: 0m, minibarCheckRequired: true);

        var (_, folioId) = await CheckInAsync(client);
        var posted = await client.PostJsonAsync($"/api/hotel/folios/{folioId}/charges",
            new { chargeType = "Service", description = "Laundry", quantity = 1, unitPrice = 500m });
        Assert.Equal(HttpStatusCode.OK, posted.StatusCode);

        // The folio carries the flag so the UI can prompt.
        var folio = await client.GetJsonAsync<FolioDto>($"/api/hotel/folios/{folioId}");
        Assert.True(folio!.MinibarCheckRequired);

        // Settle without the confirmation is refused.
        var refused = await client.PostJsonAsync($"/api/hotel/folios/{folioId}/settle",
            new { paymentMode = "Cash", amount = 500m, minibarChecked = false });
        Assert.Equal(HttpStatusCode.BadRequest, refused.StatusCode);
        Assert.Contains("minibar", await refused.Content.ReadAsStringAsync(), StringComparison.OrdinalIgnoreCase);

        // With the confirmation it settles.
        var ok = await client.PostJsonAsync($"/api/hotel/folios/{folioId}/settle",
            new { paymentMode = "Cash", amount = 500m, minibarChecked = true });
        Assert.Equal(HttpStatusCode.OK, ok.StatusCode);
        var after = await client.GetJsonAsync<FolioDto>($"/api/hotel/folios/{folioId}");
        Assert.Equal("Settled", after!.Status);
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
