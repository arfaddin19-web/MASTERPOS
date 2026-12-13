using System.Net;
using MasterPOS.Application.Hotel;
using MasterPOS.Tests.Testing;

namespace MasterPOS.Tests;

/// <summary>
/// Stay changes — the third leg of the stay lifecycle (check-in → in-house →
/// settle), which the module never had: a guest who extends, moves rooms or
/// leaves early had no path except hand-editing.
///
/// Pinned here, end to end:
/// <list type="bullet">
/// <item><b>Extend</b> pushes the stay's expected check-out AND the booking's
/// departure together (occupancy reads Reservation.DepartureDate — moving only
/// one would skew the reports); backwards/past dates are refused.</item>
/// <item><b>Move</b> follows the guest everywhere: the folio's DENORMALISED
/// room number, the room board (old room → Vacant + Dirty, new → Occupied),
/// and it refuses non-vacant and not-yet-cleaned targets.</item>
/// <item><b>End early</b> = the normal check-out before the expected date,
/// which now closes the booking's departure to TODAY so reports count only
/// the nights actually kept (the audit never posted the unused ones).</item>
/// </list>
/// Every room/room-type is unique to this test, so the shared fixture
/// database cannot move the numbers.
/// </summary>
[Collection(ApiCollection.Name)]
public class HotelStayChangeTests(ApiTestFixture fixture)
{
    private HttpClient Client => fixture.AdminClient;

    private static string Day(int offset) => DateOnly.FromDateTime(DateTime.Today.AddDays(offset)).ToString("yyyy-MM-dd");

    private async Task<Guid> NewRoomTypeAsync()
    {
        var roomType = await (await Client.PostJsonAsync("/api/hotel/room-types", new
        {
            name = ApiTestFixture.Unique("Stay Change Type"),
            shortCode = (string?)null,
            bedType = "Double",
            maxAdults = (byte)2,
            maxChildren = (byte)1,
            extraBedAllowed = false,
            isActive = true,
            amenityIds = Array.Empty<Guid>(),
        })).ReadAsAsync<RoomTypeDto>();
        return roomType.Id;
    }

    private async Task<Guid> NewRoomAsync(Guid roomTypeId)
    {
        var room = await (await Client.PostJsonAsync("/api/hotel/rooms", new
        {
            roomNumber = ApiTestFixture.Unique("SC"),
            roomTypeId,
            isSmoking = false,
            isActive = true,
        })).ReadAsAsync<RoomDto>();
        return room.Id;
    }

    private async Task<Guid> NewGuestAsync(string phone)
    {
        var guest = await (await Client.PostJsonAsync("/api/hotel/guests", new
        {
            guestName = ApiTestFixture.Unique("Stay Change Guest"),
            phone,
            isVip = false,
            isDoNotRent = false,
            loyaltyPoints = 0,
            isActive = true,
        })).ReadAsAsync<GuestDto>();
        return guest.Id;
    }

    private async Task<ReservationDto> NewBookingAsync(Guid roomTypeId, Guid guestId, int departureOffset, int arrivalOffset = 0)
    {
        return await (await Client.PostJsonAsync("/api/hotel/reservations", new
        {
            guestId,
            arrivalDate = Day(arrivalOffset),
            departureDate = Day(departureOffset),
            adults = 2,
            children = 0,
            source = "Phone",
            status = "Confirmed",
            advanceAmount = 0m,
            rooms = new[] { new { roomTypeId, nightlyRate = 1000m } },
        })).ReadAsAsync<ReservationDto>();
    }

    private async Task<RoomStayDto> CheckInAsync(Guid roomId, Guid guestId, Guid? reservationId = null, string? expectedCheckOut = null)
    {
        return await (await Client.PostJsonAsync("/api/hotel/front-desk/check-in", new
        {
            roomId,
            guestId,
            reservationId,
            expectedCheckOut = expectedCheckOut ?? Day(1),
            nightlyRate = 1000m,
        })).ReadAsAsync<RoomStayDto>();
    }

    [Fact]
    public async Task Extending_a_stay_moves_the_stay_and_the_booking_together()
    {
        var roomTypeId = await NewRoomTypeAsync();
        var roomId = await NewRoomAsync(roomTypeId);
        var guestId = await NewGuestAsync("9800000081");
        var booking = await NewBookingAsync(roomTypeId, guestId, departureOffset: 3);
        var stay = await CheckInAsync(roomId, guestId, booking.Id, booking.DepartureDate.ToString("yyyy-MM-dd"));
        Assert.Equal("InHouse", stay.Status);

        // Extend to +5: BOTH the stay and the booking move (occupancy reads
        // the booking's departure).
        var extended = await (await Client.PostJsonAsync($"/api/hotel/front-desk/stays/{stay.Id}/extend",
            new { expectedCheckOut = Day(5) })).ReadAsAsync<RoomStayDto>();
        Assert.Equal(Day(5), extended.ExpectedCheckOut.ToString("yyyy-MM-dd"));

        var reloaded = await Client.GetJsonAsync<ReservationDto>($"/api/hotel/reservations/{booking.Id}");
        Assert.Equal(Day(5), reloaded!.DepartureDate.ToString("yyyy-MM-dd"));

        // Backwards and past dates are refused.
        var backwards = await Client.PostJsonAsync($"/api/hotel/front-desk/stays/{stay.Id}/extend",
            new { expectedCheckOut = Day(2) });
        Assert.Equal(HttpStatusCode.BadRequest, backwards.StatusCode);

        var past = await Client.PostJsonAsync($"/api/hotel/front-desk/stays/{stay.Id}/extend",
            new { expectedCheckOut = Day(-1) });
        Assert.Equal(HttpStatusCode.BadRequest, past.StatusCode);
    }

    [Fact]
    public async Task Moving_a_guest_follows_the_folio_and_the_room_board()
    {
        var roomTypeId = await NewRoomTypeAsync();
        var roomA = await NewRoomAsync(roomTypeId);
        var roomB = await NewRoomAsync(roomTypeId);
        var roomC = await NewRoomAsync(roomTypeId);
        var guest1 = await NewGuestAsync("9800000082");
        var guest2 = await NewGuestAsync("9800000083");

        var stay1 = await CheckInAsync(roomA, guest1);
        var folio = await Client.GetJsonAsync<FolioDto>($"/api/hotel/folios/stay/{stay1.Id}");
        var roomNumberA = folio!.RoomNumber;

        // Move A → B: the folio's denormalised room number follows.
        var moved = await (await Client.PostJsonAsync($"/api/hotel/front-desk/stays/{stay1.Id}/move",
            new { roomId = roomB })).ReadAsAsync<RoomStayDto>();
        Assert.NotEqual(roomNumberA, moved.RoomNumber);

        var folioAfter = await Client.GetJsonAsync<FolioDto>($"/api/hotel/folios/stay/{stay1.Id}");
        Assert.Equal(moved.RoomNumber, folioAfter!.RoomNumber);

        // Board: old room freed (and dirty — the guest's things just left),
        // new room occupied.
        var board = await Client.GetJsonAsync<List<RoomBoardRowDto>>("/api/hotel/front-desk/room-board");
        var oldRoom = board.Single(r => r.RoomId == roomA);
        var newRoom = board.Single(r => r.RoomId == roomB);
        Assert.Equal("Vacant", oldRoom.Occupancy);
        Assert.Equal("Occupied", newRoom.Occupancy);

        // Guards: into an occupied room and into a not-yet-cleaned room both
        // refuse; so does moving to the room the guest is already in.
        var stay2 = await CheckInAsync(roomC, guest2);
        var occupied = await Client.PostJsonAsync($"/api/hotel/front-desk/stays/{stay2.Id}/move",
            new { roomId = roomB });
        Assert.Equal(HttpStatusCode.BadRequest, occupied.StatusCode);
        Assert.Contains("not vacant", await occupied.Content.ReadAsStringAsync(), StringComparison.OrdinalIgnoreCase);

        var dirty = await Client.PostJsonAsync($"/api/hotel/front-desk/stays/{stay2.Id}/move",
            new { roomId = roomA });
        Assert.Equal(HttpStatusCode.BadRequest, dirty.StatusCode);
        Assert.Contains("cleaned", await dirty.Content.ReadAsStringAsync(), StringComparison.OrdinalIgnoreCase);

        var same = await Client.PostJsonAsync($"/api/hotel/front-desk/stays/{stay2.Id}/move",
            new { roomId = roomC });
        Assert.Equal(HttpStatusCode.BadRequest, same.StatusCode);
    }

    [Fact]
    public async Task Checking_out_early_closes_the_booking_to_today()
    {
        var roomTypeId = await NewRoomTypeAsync();
        var roomId = await NewRoomAsync(roomTypeId);
        var guestId = await NewGuestAsync("9800000084");
        // Arrived two days ago, booked through +3 — a real multi-day stay the
        // guest now ends early.
        var booking = await NewBookingAsync(roomTypeId, guestId, departureOffset: 3, arrivalOffset: -2);
        var stay = await CheckInAsync(roomId, guestId, booking.Id, booking.DepartureDate.ToString("yyyy-MM-dd"));
        Assert.Equal(Day(3), stay.ExpectedCheckOut.ToString("yyyy-MM-dd"));

        // Leave today, three days early. Balance is zero (no audit has posted
        // nights), so the direct check-out is allowed…
        var checkOut = await Client.PostJsonAsync($"/api/hotel/front-desk/stays/{stay.Id}/check-out", new { });
        Assert.Equal(HttpStatusCode.OK, checkOut.StatusCode);

        // …and the booking's departure closes to TODAY, so occupancy and
        // revenue count only the nights actually kept.
        var reloaded = await Client.GetJsonAsync<ReservationDto>($"/api/hotel/reservations/{booking.Id}");
        Assert.Equal("CheckedOut", reloaded!.Status);
        Assert.Equal(Day(0), reloaded.DepartureDate.ToString("yyyy-MM-dd"));
    }
}
