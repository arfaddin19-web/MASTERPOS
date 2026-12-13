using System.Net;
using MasterPOS.Application.Hotel;
using MasterPOS.Tests.Testing;

namespace MasterPOS.Tests;

/// <summary>
/// Banquet module (section-3 slice 5) — the dropped dbo.Banquet* tables
/// rebuilt as a real module.
///
/// Pinned here:
/// <list type="bullet">
/// <item>masters round-trip with unique names and validation refusals;</item>
/// <item><b>one live booking per hall per date</b> — the conflict guard that
/// the module exists for: same hall+date refused while live, freed by a
/// cancellation, different hall/date fine;</item>
/// <item>the status flow Booked → Confirmed → Completed (+ Cancelled from the
/// first two), terminal states enforced, advance capped at the rate.</item>
/// </list>
/// Halls/packages use unique (test-generated) names, so the shared fixture
/// database's other data cannot collide with these assertions.
/// </summary>
[Collection(ApiCollection.Name)]
public class HotelBanquetTests(ApiTestFixture fixture)
{
    private HttpClient Client => fixture.AdminClient;

    private static string Day(int offset) => DateOnly.FromDateTime(DateTime.Today.AddDays(offset)).ToString("yyyy-MM-dd");

    private async Task<Guid> NewHallAsync(string name, int capacity = 200)
    {
        var hall = await (await Client.PostJsonAsync("/api/hotel/banquet/halls", new
        {
            name,
            capacity,
            location = (string?)null,
            notes = (string?)null,
            isActive = true,
        })).ReadAsAsync<BanquetHallDto>();
        return hall.Id;
    }

    private async Task<Guid> NewBookingAsync(Guid hallId, Guid? packageId, string eventName, string date, decimal rate = 50000m)
    {
        var booking = await (await Client.PostJsonAsync("/api/hotel/banquet/bookings", new
        {
            banquetHallId = hallId,
            banquetPackageId = packageId,
            eventName,
            customerName = "Banquet Customer",
            phone = "9800000121",
            eventDate = date,
            startTime = (string?)null,
            endTime = (string?)null,
            expectedPax = 120,
            rate,
            advanceAmount = 10000m,
            notes = (string?)null,
        })).ReadAsAsync<BanquetBookingDto>();
        return booking.Id;
    }

    [Fact]
    public async Task Halls_and_packages_round_trip_with_validation_refusals()
    {
        var hallName = ApiTestFixture.Unique("Grand Hall");
        var hallId = await NewHallAsync(hallName, 250);

        // Duplicate hall name is refused; capacity must be positive.
        var duplicate = await Client.PostJsonAsync("/api/hotel/banquet/halls",
            new { name = hallName, capacity = 100, location = (string?)null, notes = (string?)null, isActive = true });
        Assert.Equal(HttpStatusCode.BadRequest, duplicate.StatusCode);
        Assert.Contains("already exists", await duplicate.Content.ReadAsStringAsync(), StringComparison.OrdinalIgnoreCase);

        var zeroCapacity = await Client.PostJsonAsync("/api/hotel/banquet/halls",
            new { name = ApiTestFixture.Unique("Zero Hall"), capacity = 0, location = (string?)null, notes = (string?)null, isActive = true });
        Assert.Equal(HttpStatusCode.BadRequest, zeroCapacity.StatusCode);

        // Update moves it.
        var updated = await (await Client.PutJsonAsync($"/api/hotel/banquet/halls/{hallId}", new
        {
            name = hallName,
            capacity = 300,
            location = "Rooftop",
            notes = (string?)null,
            isActive = true,
        })).ReadAsAsync<BanquetHallDto>();
        Assert.Equal(300, updated.Capacity);
        Assert.Equal("Rooftop", updated.Location);

        // Deactivating hides it from the active list the booking form reads.
        await Client.PatchJsonAsync($"/api/hotel/banquet/halls/{hallId}/active", new { isActive = false });
        var active = await Client.GetJsonAsync<List<BanquetHallDto>>("/api/hotel/banquet/halls?activeOnly=true");
        Assert.DoesNotContain(active, h => h.Id == hallId);
        await Client.PatchJsonAsync($"/api/hotel/banquet/halls/{hallId}/active", new { isActive = true });

        // Packages: round-trip + negative price refused.
        var packageName = ApiTestFixture.Unique("Wedding Pack");
        var package = await (await Client.PostJsonAsync("/api/hotel/banquet/packages", new
        {
            name = packageName,
            description = "Decor + dinner",
            price = 75000m,
            isActive = true,
        })).ReadAsAsync<BanquetPackageDto>();
        Assert.Equal(75000m, package.Price);

        var negative = await Client.PostJsonAsync("/api/hotel/banquet/packages",
            new { name = ApiTestFixture.Unique("Bad Pack"), description = (string?)null, price = -1m, isActive = true });
        Assert.Equal(HttpStatusCode.BadRequest, negative.StatusCode);
    }

    [Fact]
    public async Task Only_one_live_booking_per_hall_per_date_and_the_status_flow_is_guarded()
    {
        var hallA = await NewHallAsync(ApiTestFixture.Unique("Conflict Hall A"));
        var hallB = await NewHallAsync(ApiTestFixture.Unique("Conflict Hall B"));
        var packageId = await (await Client.PostJsonAsync("/api/hotel/banquet/packages", new
        {
            name = ApiTestFixture.Unique("Conflict Pack"),
            description = (string?)null,
            price = 60000m,
            isActive = true,
        })).ReadAsAsync<BanquetPackageDto>();

        var date = Day(7);
        var first = await NewBookingAsync(hallA, packageId.Id, "First Event", date);

        // The conflict guard: same hall, same date, still live → refused.
        var clash = await Client.PostJsonAsync("/api/hotel/banquet/bookings", new
        {
            banquetHallId = hallA,
            banquetPackageId = (Guid?)null,
            eventName = "Clashing Event",
            customerName = "Someone Else",
            phone = "9800000122",
            eventDate = date,
            startTime = (string?)null,
            endTime = (string?)null,
            expectedPax = 50,
            rate = 10000m,
            advanceAmount = 0m,
            notes = (string?)null,
        });
        Assert.Equal(HttpStatusCode.BadRequest, clash.StatusCode);
        Assert.Contains("already booked", await clash.Content.ReadAsStringAsync(), StringComparison.OrdinalIgnoreCase);

        // A different hall on the same date, and the same hall on another
        // date, are both fine. (IDs are captured — event names are fixed
        // strings, so a previous run's leftover would break a name lookup.)
        var otherHallBooking = await NewBookingAsync(hallB, null, "Other Hall Event", date);
        await NewBookingAsync(hallA, null, "Next Day Event", Day(8));

        // Advance may never exceed the rate.
        var badAdvance = await Client.PostJsonAsync("/api/hotel/banquet/bookings", new
        {
            banquetHallId = hallB,
            banquetPackageId = (Guid?)null,
            eventName = "Bad Advance",
            customerName = "X",
            phone = "9800000123",
            eventDate = Day(9),
            startTime = (string?)null,
            endTime = (string?)null,
            expectedPax = 10,
            rate = 1000m,
            advanceAmount = 5000m,
            notes = (string?)null,
        });
        Assert.Equal(HttpStatusCode.BadRequest, badAdvance.StatusCode);
        Assert.Contains("Advance cannot exceed", await badAdvance.Content.ReadAsStringAsync(), StringComparison.OrdinalIgnoreCase);

        // Status flow: Booked → Confirmed → Completed, terminal afterwards.
        var confirmed = await (await Client.PatchJsonAsync($"/api/hotel/banquet/bookings/{first}/status",
            new { status = "Confirmed" })).ReadAsAsync<BanquetBookingDto>();
        Assert.Equal("Confirmed", confirmed.Status);

        // Skipping straight to Completed from Booked is refused (this one is
        // already Confirmed, so use the OTHER booking for the refusal).
        var skip = await Client.PatchJsonAsync($"/api/hotel/banquet/bookings/{otherHallBooking}/status",
            new { status = "Completed" });
        Assert.Equal(HttpStatusCode.BadRequest, skip.StatusCode);

        var completed = await (await Client.PatchJsonAsync($"/api/hotel/banquet/bookings/{first}/status",
            new { status = "Completed" })).ReadAsAsync<BanquetBookingDto>();
        Assert.Equal("Completed", completed.Status);

        // Completed is terminal: no cancel, no un-complete.
        var afterDone = await Client.PatchJsonAsync($"/api/hotel/banquet/bookings/{first}/status",
            new { status = "Cancelled" });
        Assert.Equal(HttpStatusCode.BadRequest, afterDone.StatusCode);

        // Cancelling FREES the slot: hallB/date had only the booking we just
        // cancelled, so a new one there must now succeed.
        var cancel = await Client.PatchJsonAsync($"/api/hotel/banquet/bookings/{otherHallBooking}/status",
            new { status = "Cancelled" });
        Assert.Equal(HttpStatusCode.OK, cancel.StatusCode);
        await NewBookingAsync(hallB, null, "Waitlisted Event", date);
    }
}
