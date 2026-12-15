using System.Net;
using System.Net.Http.Headers;
using MasterPOS.Application.Auth;
using MasterPOS.Application.Hotel;
using MasterPOS.Application.Setup;
using MasterPOS.Infrastructure.Persistence;
using MasterPOS.Tests.Testing;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;

namespace MasterPOS.Tests;

/// <summary>
/// Night-audit POSTING — the punch list's "thin on night-audit posting" area.
/// <see cref="HotelNightAuditReopenTests"/> pins the undo path (reverse,
/// re-post, settled-folio guard, no-show pricing); this class pins the
/// FORWARD path those tests only walk sideways:
/// <list type="bullet">
/// <item>a run posts one room-night charge per in-house stay at the stay's
/// rate — type Room, a real business date, the night-audit description —
/// and rolls the business date forward with the notes recorded;</item>
/// <item><b>the second-run guard fires BEFORE any charge is posted</b> (the
/// "already been run" check sits ahead of <c>PostRoomChargesAsync</c>) —
/// a double click on Run can never double-bill a guest;</item>
/// <item>a quiet night (nobody in house) still closes the day.</item>
/// </list>
///
/// <para><b>Why its own database:</b> same reason as the reopen tests — the
/// audit is company-wide state (one day-end row per date advances the
/// business date for EVERYONE), so sharing the fixture database would make
/// this class order-dependent against every other hotel test. Each test
/// provisions its own company on a throwaway database and drops it in
/// Dispose.</para>
/// </summary>
[Collection(ApiCollection.Name)]
public class HotelNightAuditPostingTests : IDisposable
{
    private readonly ApiTestFixture _fixture;
    private readonly string _dbName;
    private readonly string _tag;
    private WebApplicationFactory<Program>? _host;

    public HotelNightAuditPostingTests(ApiTestFixture fixture)
    {
        _fixture = fixture;
        _tag = Guid.NewGuid().ToString("N")[..8];
        _dbName = $"MasterPOSTests_HPost_{_tag}";
    }

    /// <summary>Same server as the fixture, different (fresh) database —
    /// Pooling=false so no pooled connection survives to block the DROP.</summary>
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
    /// database, returning an authenticated admin client — OnPrem mode, so
    /// setup seeds the hotel starter data and no org code is involved.</summary>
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

        var username = $"post{_tag}";
        var setupResponse = await client.PostJsonAsync("/api/setup", new SetupCompanyRequest(
            CompanyName: $"Hotel Posting {_tag}",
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
            AdminFullName: "Posting Owner",
            AdminUsername: username,
            AdminPassword: "PostingPass!123",
            AdminEmail: null));
        Assert.Equal(HttpStatusCode.OK, setupResponse.StatusCode);

        var login = await client.PostJsonAsync("/api/auth/login", new { username, password = "PostingPass!123" });
        Assert.Equal(HttpStatusCode.OK, login.StatusCode);
        var session = await login.ReadAsAsync<LoginResponse>();

        var admin = _host.CreateClient();
        admin.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", session.AccessToken);
        return admin;
    }

    /// <summary>An in-house guest (rate 1500) with a folio the test owns —
    /// expected check-out two days out, so the run posts the night(s) up to
    /// the business date being closed.</summary>
    private async Task<(Guid StayId, Guid FolioId)> CheckInAsync(HttpClient client)
    {
        var roomType = await (await client.PostJsonAsync("/api/hotel/room-types", new
        {
            name = "Post Type 101",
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
            roomNumber = "PO-101",
            roomTypeId = roomType.Id,
            isSmoking = false,
            isActive = true,
        })).ReadAsAsync<RoomDto>();

        var guest = await (await client.PostJsonAsync("/api/hotel/guests", new
        {
            guestName = "Posting Guest",
            phone = "9800000061",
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
            nightlyRate = 1500m,
        })).ReadAsAsync<RoomStayDto>();

        var folio = await client.GetJsonAsync<FolioDto>($"/api/hotel/folios/stay/{stay.Id}");
        Assert.Equal(0m, folio!.TotalCharges);
        return (stay.Id, folio.Id);
    }

    [Fact]
    public async Task Run_posts_the_room_night_and_a_second_run_is_refused_before_touching_anything()
    {
        var client = await NewCompanyAsync();
        var (stayId, _) = await CheckInAsync(client);

        var before = await client.GetJsonAsync<NightAuditDto>("/api/hotel/night-audit");
        Assert.Null(before!.LastRunAtUtc); // fresh company: nothing ever closed
        var businessDate = before.BusinessDate;

        var after = await (await client.PostJsonAsync("/api/hotel/night-audit/run", new { notes = "posting test" }))
            .ReadAsAsync<NightAuditDto>();
        Assert.NotNull(after.LastRunAtUtc);
        Assert.Equal("posting test", after.LastNotes);                 // day-end notes round-trip
        Assert.Equal(businessDate.AddDays(1), after.BusinessDate);     // the closed day rolled forward

        // The charge itself: type Room, the stay's rate to the rupee, a real
        // business date, the night-audit description — and the bill's net is
        // a whole multiple of the rate (count of nights varies only across
        // the UTC/local midnight window, so assert the SHAPE, not a fixed 1).
        var folio = await client.GetJsonAsync<FolioDto>($"/api/hotel/folios/stay/{stayId}");
        var nights = folio!.Charges
            .Where(c => c.ChargeType == "Room" && c.Amount > 0 && c.SourceChargeId is null)
            .ToList();
        Assert.NotEmpty(nights);
        Assert.All(nights, c =>
        {
            Assert.Equal(1500m, c.Amount);
            Assert.NotNull(c.BusinessDate);
            Assert.Contains("night audit", c.Description);
        });
        Assert.Equal(1500m * nights.Count, folio.TotalCharges);

        // THE GUARD: a second run for the same date is refused BEFORE
        // PostRoomChargesAsync is ever reached — the bill must not grow by
        // so much as a rupee (a double-click on Run can never double-bill).
        var again = await client.PostJsonAsync("/api/hotel/night-audit/run", new { notes = "second" });
        Assert.Equal(HttpStatusCode.BadRequest, again.StatusCode);
        Assert.Contains("already been run", await again.Content.ReadAsStringAsync(), StringComparison.OrdinalIgnoreCase);

        var afterSecond = await client.GetJsonAsync<FolioDto>($"/api/hotel/folios/stay/{stayId}");
        Assert.Equal(folio.TotalCharges, afterSecond!.TotalCharges);
        Assert.Equal(nights.Count, afterSecond.Charges
            .Count(c => c.ChargeType == "Room" && c.Amount > 0 && c.SourceChargeId is null));
    }

    [Fact]
    public async Task Running_the_audit_with_nobody_in_house_still_closes_the_day()
    {
        var client = await NewCompanyAsync();

        // No check-ins at all: PostRoomChargesAsync returns 0 immediately,
        // but the day-end row must still be written — otherwise the business
        // date could never advance on a quiet property.
        var after = await (await client.PostJsonAsync("/api/hotel/night-audit/run", new { notes = "quiet night" }))
            .ReadAsAsync<NightAuditDto>();
        Assert.NotNull(after.LastRunAtUtc);
        Assert.Equal(0, after.InHouse);
        Assert.Equal(0, after.RoomChargeCount);
        Assert.Equal(0m, after.RoomChargeAmount);
        Assert.Equal("quiet night", after.LastNotes);

        // The guard does not depend on having had stays either.
        var again = await client.PostJsonAsync("/api/hotel/night-audit/run", new { notes = "again" });
        Assert.Equal(HttpStatusCode.BadRequest, again.StatusCode);
        Assert.Contains("already been run", await again.Content.ReadAsStringAsync(), StringComparison.OrdinalIgnoreCase);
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
