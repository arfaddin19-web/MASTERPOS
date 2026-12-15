using System.Net;
using MasterPOS.Api.Web;
using MasterPOS.Application.Hotel;
using MasterPOS.Infrastructure.Persistence;
using MasterPOS.Tests.Testing;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace MasterPOS.Tests;

/// <summary>
/// Notifications — the hotel bell (section-3 slice 6).
///
/// The feed mixes two kinds with different lifetimes, both pinned here:
/// <list type="bullet">
/// <item><b>Computed alerts</b> derive from live state at read time (so they
/// can never go stale): an arrival due today that hasn't checked in, and an
/// in-house stay past its expected check-out;</item>
/// <item><b>Stored events</b> record one-off happenings — an online booking
/// writes one — and "mark all read" clears only those (alerts clear
/// themselves when the state does).</item>
/// </list>
/// Alerts are asserted by PRESENCE (kind), not by count: the shared fixture
/// database legitimately carries other tests' arrivals and stays.
/// </summary>
[Collection(ApiCollection.Name)]
public class HotelNotificationTests
{
    private readonly ApiTestFixture _fixture;
    public HotelNotificationTests(ApiTestFixture fixture) => _fixture = fixture;

    private HttpClient Admin => _fixture.AdminClient;

    private static string Day(int offset) => DateOnly.FromDateTime(DateTime.Today.AddDays(offset)).ToString("yyyy-MM-dd");

    [Fact]
    public async Task Derived_alerts_report_arrivals_and_overdue_departures()
    {
        // An arrival TODAY (not checked in) → the arrivals alert.
        var roomType = await (await Admin.PostJsonAsync("/api/hotel/room-types", new
        {
            name = ApiTestFixture.Unique("Notify Type"),
            shortCode = (string?)null,
            bedType = "Double",
            maxAdults = (byte)2,
            maxChildren = (byte)1,
            extraBedAllowed = false,
            isActive = true,
            amenityIds = Array.Empty<Guid>(),
        })).ReadAsAsync<RoomTypeDto>();
        var guest = await (await Admin.PostJsonAsync("/api/hotel/guests", new
        {
            guestName = ApiTestFixture.Unique("Notify Guest"),
            phone = "9800000131",
            isVip = false,
            isDoNotRent = false,
            loyaltyPoints = 0,
            isActive = true,
        })).ReadAsAsync<GuestDto>();

        await Admin.PostJsonAsync("/api/hotel/reservations", new
        {
            guestId = guest.Id,
            arrivalDate = Day(0),
            departureDate = Day(2),
            adults = 2,
            children = 0,
            source = "Phone",
            status = "Confirmed",
            advanceAmount = 0m,
            rooms = new[] { new { roomTypeId = roomType.Id, nightlyRate = 1000m } },
        });

        // An in-house stay whose expected check-out is ALREADY PAST → the
        // overdue alert. The API refuses past dates (CheckInAsync guards it),
        // so check in validly for TODAY and back-date the row directly — the
        // natural path to this state is simply "nobody checked them out
        // yesterday". The fixture company's business date is today because
        // nothing has ever run an audit against it.
        var room = await (await Admin.PostJsonAsync("/api/hotel/rooms", new
        {
            roomNumber = ApiTestFixture.Unique("NT"),
            roomTypeId = roomType.Id,
            isSmoking = false,
            isActive = true,
        })).ReadAsAsync<RoomDto>();
        var stay = await (await Admin.PostJsonAsync("/api/hotel/front-desk/check-in", new
        {
            roomId = room.Id,
            guestId = guest.Id,
            expectedCheckOut = Day(0),
            nightlyRate = 1000m,
        })).ReadAsAsync<RoomStayDto>();
        Assert.Equal("InHouse", stay.Status);

        using (var scope = _fixture.Factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<MasterPosDbContext>();
            var yesterday = DateOnly.FromDateTime(DateTime.Today.AddDays(-1));
            await db.Database.ExecuteSqlInterpolatedAsync(
                $"UPDATE Hotel.RoomStays SET ExpectedCheckOut = {yesterday} WHERE Id = {stay.Id}");
        }

        var feed = await Admin.GetJsonAsync<HotelNotificationFeedDto>("/api/hotel/notifications");
        Assert.Contains(feed!.Alerts, a => a.Kind == "arrivals");
        Assert.Contains(feed.Alerts, a => a.Kind == "overdue");
        Assert.All(feed.Alerts, a => Assert.False(string.IsNullOrWhiteSpace(a.Link)));
    }

    [Fact]
    public async Task An_online_booking_writes_an_event_and_mark_all_read_clears_only_events()
    {
        // Booking-engine host (disabled elsewhere, enabled here) with the
        // fixture's tenant pinned — same shape as BookingEngineTests.
        using var host = _fixture.CreateModeHost(
            "OnPrem",
            connectionString: null,
            ("BookingEngine:Enabled", "true"),
            ("BookingEngine:CompanyId", _fixture.CompanyId.ToString()),
            ("BookingEngine:BranchId", _fixture.BranchId.ToString()));
        var anon = host.CreateClient();

        // Price the default plan for one type (the seeded plan ships unpriced).
        var roomType = await (await Admin.PostJsonAsync("/api/hotel/room-types", new
        {
            name = ApiTestFixture.Unique("Bell Type"),
            shortCode = (string?)null,
            bedType = "Double",
            maxAdults = (byte)2,
            maxChildren = (byte)1,
            extraBedAllowed = false,
            isActive = true,
            amenityIds = Array.Empty<Guid>(),
        })).ReadAsAsync<RoomTypeDto>();
        await (await Admin.PostJsonAsync("/api/hotel/rooms", new
        {
            roomNumber = ApiTestFixture.Unique("BL"),
            roomTypeId = roomType.Id,
            isSmoking = false,
            isActive = true,
        })).ReadAsAsync<RoomDto>();

        var plans = await Admin.GetJsonAsync<List<RatePlanDto>>("/api/hotel/rate-plans");
        var plan = plans.Single(p => p.IsDefault);
        await Admin.PutJsonAsync($"/api/hotel/rate-plans/{plan.Id}", new UpsertRatePlanRequest
        {
            Name = plan.Name,
            MealPlan = plan.MealPlan,
            GuestCategoryId = plan.GuestCategoryId,
            ValidFrom = plan.ValidFrom,
            ValidTo = plan.ValidTo,
            ApplicableDaysMask = plan.ApplicableDaysMask,
            CancellationPolicyId = plan.CancellationPolicyId,
            CompanyName = plan.CompanyName,
            Priority = plan.Priority,
            TaxInclusive = plan.TaxInclusive,
            IsDefault = true,
            IsActive = true,
            Rates = new List<RatePlanRateInput>
            {
                new() { RoomTypeId = roomType.Id, NightlyRate = 4000m },
            },
        });

        var booking = await (await anon.PostJsonAsync("/api/booking/reservations", new
        {
            guestName = "Bell Guest",
            phone = "9800000132",
            arrivalDate = Day(1),
            departureDate = Day(2),
            roomTypeId = roomType.Id,
            rooms = 1,
            adults = 2,
            children = 0,
        })).ReadAsAsync<PublicBookingDto>();

        // The event landed, unread, carrying the reservation number.
        var feed = await Admin.GetJsonAsync<HotelNotificationFeedDto>("/api/hotel/notifications");
        var evt = feed!.Events.Single(e => e.Kind == "OnlineBooking" && e.Title.Contains(booking.ReservationNumber));
        Assert.False(evt.IsRead);
        Assert.Equal(booking.ReservationId, evt.RelatedId);

        // Mark-all-read clears EVENTS only — computed alerts are state and
        // have nothing to flip (they may well be present from other data).
        var flipped = await (await Admin.PostJsonAsync("/api/hotel/notifications/read-all", new { }))
            .ReadAsAsync<int>();
        Assert.True(flipped >= 1);

        var after = await Admin.GetJsonAsync<HotelNotificationFeedDto>("/api/hotel/notifications");
        Assert.DoesNotContain(after!.Events, e => e.Kind == "OnlineBooking" && e.Title.Contains(booking.ReservationNumber) && !e.IsRead);
    }

    /// <summary>Parked item 3: a check-out is the moment the room turns
    /// Vacant/Dirty — the bell must hand housekeeping a "needs cleaning"
    /// event carrying the room number, unread, pointing at the stay.</summary>
    [Fact]
    public async Task Checking_out_writes_a_room_needs_cleaning_event()
    {
        var roomType = await (await Admin.PostJsonAsync("/api/hotel/room-types", new
        {
            name = ApiTestFixture.Unique("Clean Type"),
            shortCode = (string?)null,
            bedType = "Double",
            maxAdults = (byte)2,
            maxChildren = (byte)1,
            extraBedAllowed = false,
            isActive = true,
            amenityIds = Array.Empty<Guid>(),
        })).ReadAsAsync<RoomTypeDto>();
        var room = await (await Admin.PostJsonAsync("/api/hotel/rooms", new
        {
            roomNumber = ApiTestFixture.Unique("CL"),
            roomTypeId = roomType.Id,
            isSmoking = false,
            isActive = true,
        })).ReadAsAsync<RoomDto>();
        var guest = await (await Admin.PostJsonAsync("/api/hotel/guests", new
        {
            guestName = ApiTestFixture.Unique("Clean Guest"),
            phone = "9800000133",
            isVip = false,
            isDoNotRent = false,
            loyaltyPoints = 0,
            isActive = true,
        })).ReadAsAsync<GuestDto>();

        // nightlyRate 0 → the folio's balance is 0, so the check-out money
        // guard passes without a settle (this test is about the event, not
        // the billing path).
        var stay = await (await Admin.PostJsonAsync("/api/hotel/front-desk/check-in", new
        {
            roomId = room.Id,
            guestId = guest.Id,
            expectedCheckOut = Day(1),
            nightlyRate = 0m,
        })).ReadAsAsync<RoomStayDto>();
        Assert.Equal("InHouse", stay!.Status);

        var checkedOut = await Admin.PostJsonAsync($"/api/hotel/front-desk/stays/{stay.Id}/check-out", new { });
        Assert.Equal(HttpStatusCode.OK, checkedOut.StatusCode);

        // The event: one per stay (RelatedId pins it to THIS check-out, so
        // other tests' events in the shared feed can't satisfy or spoil the
        // assertion), unread, naming the room.
        var feed = await Admin.GetJsonAsync<HotelNotificationFeedDto>("/api/hotel/notifications");
        var evt = feed!.Events.Single(e => e.Kind == "RoomNeedsCleaning" && e.RelatedId == stay.Id);
        Assert.False(evt.IsRead);
        Assert.Contains(room.RoomNumber, evt.Title);
        Assert.Contains("vacant and dirty", evt.Body);
    }
}
