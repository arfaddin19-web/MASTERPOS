using System.Net;
using MasterPOS.Api.Web;
using MasterPOS.Application.Hotel;
using MasterPOS.Tests.Testing;
using Microsoft.AspNetCore.Mvc.Testing;

namespace MasterPOS.Tests;

/// <summary>
/// Booking engine (section-3 slice 4) — the public <c>/book</c> page's API.
///
/// Pinned here:
/// <list type="bullet">
/// <item><b>Disabled by default</b> — no <c>BookingEngine</c> section means
/// 404 on both routes, so an install that never asked for online booking
/// exposes nothing;</item>
/// <item>the engine offers <b>only the room types the default plan prices</b>
/// (the seeded plan ships unpriced — an empty list is correct, a 0.00 online
/// rate would be worse), books against the <b>same worst-night availability
/// the front desk sees</b> (a second booking of the last room is refused),
/// lands as a normal <b>Confirmed / Online</b> reservation in the arrivals
/// list, and <b>matches the guest by phone</b> so a repeat booker stays one
/// guest;</item>
/// <item>shape validation runs before any tenant work.</item>
/// </list>
/// Hosts pin Company/Branch to the fixture's (the shared database accumulates
/// throwaway tenants — tenant resolution must not depend on how many).
/// </summary>
[Collection(ApiCollection.Name)]
public class BookingEngineTests
{
    private readonly ApiTestFixture _fixture;
    public BookingEngineTests(ApiTestFixture fixture) => _fixture = fixture;

    private HttpClient Admin => _fixture.AdminClient;

    private WebApplicationFactory<Program> EnabledHost() => _fixture.CreateModeHost(
        "OnPrem",
        connectionString: null,
        ("BookingEngine:Enabled", "true"),
        ("BookingEngine:CompanyId", _fixture.CompanyId.ToString()),
        ("BookingEngine:BranchId", _fixture.BranchId.ToString()));

    private static string Day(int offset) => DateOnly.FromDateTime(DateTime.Today.AddDays(offset)).ToString("yyyy-MM-dd");

    [Fact]
    public async Task Disabled_by_default_both_routes_answer_404()
    {
        using var host = _fixture.CreateModeHost("OnPrem"); // no BookingEngine section
        var anon = host.CreateClient();

        var availability = await anon.GetAsync($"/api/booking/availability?from={Day(0)}&to={Day(2)}");
        Assert.Equal(HttpStatusCode.NotFound, availability.StatusCode);

        var booking = await anon.PostJsonAsync("/api/booking/reservations", new
        {
            guestName = "Nobody",
            phone = "9800000111",
            arrivalDate = Day(1),
            departureDate = Day(2),
            roomTypeId = Guid.NewGuid(),
            rooms = 1,
            adults = 1,
            children = 0,
        });
        Assert.Equal(HttpStatusCode.NotFound, booking.StatusCode);
    }

    [Fact]
    public async Task Bad_dates_are_refused_before_any_tenant_work()
    {
        using var host = EnabledHost();
        var anon = host.CreateClient();

        var sameDay = await anon.PostJsonAsync("/api/booking/reservations", new
        {
            guestName = "Same Day",
            phone = "9800000112",
            arrivalDate = Day(1),
            departureDate = Day(1),
            roomTypeId = Guid.NewGuid(),
            rooms = 1,
            adults = 1,
            children = 0,
        });
        Assert.Equal(HttpStatusCode.BadRequest, sameDay.StatusCode);
        Assert.Contains("Departure must be after arrival", await sameDay.Content.ReadAsStringAsync(), StringComparison.OrdinalIgnoreCase);

        var past = await anon.PostJsonAsync("/api/booking/reservations", new
        {
            guestName = "Past",
            phone = "9800000113",
            arrivalDate = Day(-3),
            departureDate = Day(-1),
            roomTypeId = Guid.NewGuid(),
            rooms = 1,
            adults = 1,
            children = 0,
        });
        Assert.Equal(HttpStatusCode.BadRequest, past.StatusCode);
        Assert.Contains("past", await past.Content.ReadAsStringAsync(), StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task Enabled_engine_prices_the_default_plan_and_books_against_real_availability()
    {
        using var host = EnabledHost();
        var anon = host.CreateClient();

        // Three room types: A and B get priced on the DEFAULT plan, C never
        // does. Each type gets exactly ONE room (availability counts rooms).
        async Task<Guid> NewTypeAsync(string label)
        {
            var type = await (await Admin.PostJsonAsync("/api/hotel/room-types", new
            {
                name = ApiTestFixture.Unique(label),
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
                roomNumber = ApiTestFixture.Unique("BK"),
                roomTypeId = type.Id,
                isSmoking = false,
                isActive = true,
            })).ReadAsAsync<RoomDto>();
            Assert.NotNull(room);
            return type.Id;
        }

        var typeA = await NewTypeAsync("Book Type A");
        var typeB = await NewTypeAsync("Book Type B");
        var typeC = await NewTypeAsync("Book Type C");

        // Price A and B on the seeded default plan (it ships unpriced).
        var plans = await Admin.GetJsonAsync<List<RatePlanDto>>("/api/hotel/rate-plans");
        var plan = plans.Single(p => p.IsDefault);
        var saved = await (await Admin.PutJsonAsync($"/api/hotel/rate-plans/{plan.Id}", new UpsertRatePlanRequest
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
                new() { RoomTypeId = typeA, NightlyRate = 3500m },
                new() { RoomTypeId = typeB, NightlyRate = 4200m },
            },
        })).ReadAsAsync<RatePlanDto>();
        Assert.Equal(2, saved.Rates.Count);

        // Availability offers only the PRICED types (C is invisible — the
        // seeded plan has no rate for it), at the plan's prices.
        var before = await anon.GetJsonAsync<PublicAvailabilityDto>(
            $"/api/booking/availability?from={Day(0)}&to={Day(2)}");
        var rowA = before.RoomTypes.Single(t => t.RoomTypeId == typeA);
        Assert.Equal(3500m, rowA.NightlyRate);
        Assert.Equal(rowA.TotalRooms, rowA.Available);
        Assert.Contains(before.RoomTypes, t => t.RoomTypeId == typeB);
        Assert.DoesNotContain(before.RoomTypes, t => t.RoomTypeId == typeC);

        // Book the last (only) room of type A.
        var phone = "9800000114";
        var firstResponse = await anon.PostJsonAsync("/api/booking/reservations", new
        {
            guestName = "Online Guest",
            phone,
            arrivalDate = Day(0),
            departureDate = Day(2),
            roomTypeId = typeA,
            rooms = 1,
            adults = 2,
            children = 0,
        });
        Assert.True(firstResponse.IsSuccessStatusCode, await firstResponse.Content.ReadAsStringAsync());
        var first = await firstResponse.ReadAsAsync<PublicBookingDto>();
        Assert.StartsWith("R", first.ReservationNumber);
        Assert.Equal(3500m, first.NightlyRate);

        // The front desk's numbers move: A is now full, so a second booking
        // of the same type is refused — the SAME availability the booking
        // screen shows, never a parallel calculation.
        var after = await anon.GetJsonAsync<PublicAvailabilityDto>(
            $"/api/booking/availability?from={Day(0)}&to={Day(2)}");
        Assert.Equal(0, after.RoomTypes.Single(t => t.RoomTypeId == typeA).Available);

        var full = await anon.PostJsonAsync("/api/booking/reservations", new
        {
            guestName = "Late Guest",
            phone = "9800000115",
            arrivalDate = Day(0),
            departureDate = Day(2),
            roomTypeId = typeA,
            rooms = 1,
            adults = 1,
            children = 0,
        });
        Assert.Equal(HttpStatusCode.BadRequest, full.StatusCode);
        Assert.Contains("fully booked", await full.Content.ReadAsStringAsync(), StringComparison.OrdinalIgnoreCase);

        // It landed as a normal Confirmed / Online reservation on the list.
        var reservation = await Admin.GetJsonAsync<ReservationDto>($"/api/hotel/reservations/{first.ReservationId}");
        Assert.Equal("Confirmed", reservation!.Status);
        Assert.Equal("Online", reservation.Source);
        Assert.Equal(phone, (await Admin.GetJsonAsync<GuestDto>($"/api/hotel/guests/{reservation.GuestId}")).Phone);

        // A SECOND booking with the SAME phone matches the same guest.
        var second = await (await anon.PostJsonAsync("/api/booking/reservations", new
        {
            guestName = "Online Guest",   // name is ignored for a phone match
            phone,
            arrivalDate = Day(0),
            departureDate = Day(2),
            roomTypeId = typeB,
            rooms = 1,
            adults = 1,
            children = 0,
        })).ReadAsAsync<PublicBookingDto>();
        var secondReservation = await Admin.GetJsonAsync<ReservationDto>($"/api/hotel/reservations/{second.ReservationId}");
        Assert.Equal(reservation.GuestId, secondReservation!.GuestId);
    }
}
