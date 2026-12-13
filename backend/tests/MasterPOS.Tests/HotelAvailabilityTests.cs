using System.Net;
using MasterPOS.Application.Hotel;
using MasterPOS.Tests.Testing;

namespace MasterPOS.Tests;

/// <summary>
/// Booking-screen availability (review F11): a booking used to discover a
/// room-type shortage only at check-in ("No vacant room of type X"), which is
/// how overbookings happened. Pinned here: the worst-night count over a range
/// = in-house stays + Tentative/Confirmed reservations against the type's
/// ACTIVE rooms — Tentative holds count too, so two holds can never both sell
/// the same room. Every assertion is scoped to a UNIQUE room type this test
/// owns, so the shared fixture database's other data cannot move the numbers.
/// </summary>
[Collection(ApiCollection.Name)]
public class HotelAvailabilityTests(ApiTestFixture fixture)
{
    private HttpClient Client => fixture.AdminClient;

    [Fact]
    public async Task Availability_counts_confirmed_and_tentative_demand_against_the_rooms_of_its_type()
    {
        var roomType = await (await Client.PostJsonAsync("/api/hotel/room-types", new
        {
            name = ApiTestFixture.Unique("Avail Type"),
            shortCode = (string?)null,
            bedType = "Double",
            maxAdults = (byte)2,
            maxChildren = (byte)1,
            extraBedAllowed = false,
            isActive = true,
            amenityIds = Array.Empty<Guid>(),
        })).ReadAsAsync<RoomTypeDto>();

        var room = await (await Client.PostJsonAsync("/api/hotel/rooms", new
        {
            roomNumber = ApiTestFixture.Unique("AV"),
            roomTypeId = roomType.Id,
            isSmoking = false,
            isActive = true,
        })).ReadAsAsync<RoomDto>();
        Assert.NotNull(room);

        var guest = await (await Client.PostJsonAsync("/api/hotel/guests", new
        {
            guestName = ApiTestFixture.Unique("Avail Guest"),
            phone = "9800000061",
            isVip = false,
            isDoNotRent = false,
            loyaltyPoints = 0,
            isActive = true,
        })).ReadAsAsync<GuestDto>();

        var from = DateOnly.FromDateTime(DateTime.Today).ToString("yyyy-MM-dd");
        var to = DateOnly.FromDateTime(DateTime.Today.AddDays(2)).ToString("yyyy-MM-dd");
        string AvailabilityUrl() => $"/api/hotel/front-desk/availability?from={from}&to={to}";

        // One room, nobody booked: exactly one free.
        var before = await Client.GetJsonAsync<List<RoomTypeAvailabilityDto>>(AvailabilityUrl());
        var row = before.Single(a => a.RoomTypeId == roomType.Id);
        Assert.Equal(1, row.TotalRooms);
        Assert.Equal(1, row.Available);

        // A Confirmed booking takes it.
        var confirmed = await (await Client.PostJsonAsync("/api/hotel/reservations", new
        {
            guestId = guest.Id,
            arrivalDate = from,
            departureDate = to,
            adults = 2,
            children = 0,
            source = "Phone",
            status = "Confirmed",
            advanceAmount = 0m,
            rooms = new[] { new { roomTypeId = roomType.Id, nightlyRate = 1000m } },
        })).ReadAsAsync<ReservationDto>();
        Assert.Equal("Confirmed", confirmed.Status);

        row = (await Client.GetJsonAsync<List<RoomTypeAvailabilityDto>>(AvailabilityUrl()))
            .Single(a => a.RoomTypeId == roomType.Id);
        Assert.Equal(1, row.Booked);
        Assert.Equal(0, row.Available);

        // A Tentative hold counts too — a second claim on the only room shows
        // demand 2 against 1 room, never a false "1 free".
        var hold = await Client.PostJsonAsync("/api/hotel/reservations", new
        {
            guestId = guest.Id,
            arrivalDate = from,
            departureDate = to,
            adults = 2,
            children = 0,
            source = "Phone",
            status = "Tentative",
            advanceAmount = 0m,
            rooms = new[] { new { roomTypeId = roomType.Id, nightlyRate = 1000m } },
        });
        Assert.Equal(HttpStatusCode.OK, hold.StatusCode);

        row = (await Client.GetJsonAsync<List<RoomTypeAvailabilityDto>>(AvailabilityUrl()))
            .Single(a => a.RoomTypeId == roomType.Id);
        Assert.Equal(2, row.Booked);
        Assert.Equal(0, row.Available);
    }
}
