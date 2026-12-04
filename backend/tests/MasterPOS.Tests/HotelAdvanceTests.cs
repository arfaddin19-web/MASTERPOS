using System.Net;
using MasterPOS.Application.Hotel;
using MasterPOS.Tests.Testing;

namespace MasterPOS.Tests;

/// <summary>
/// Advance/deposit collection on a booking — the money a hotel takes BEFORE
/// the guest arrives. Until this existed <c>Reservation.AdvanceAmount</c> was a
/// typed number nobody ever received (the module map's P2 gap #8), so a
/// "confirmed" booking could show an advance that was never collected.
///
/// Pinned here: a tender creates a payment row AND moves the running total, a
/// second tender accumulates, removing one takes exactly its own amount back,
/// an edit form cannot overwrite collected money, and a cancelled booking
/// refuses new advances.
/// </summary>
[Collection(ApiCollection.Name)]
public class HotelAdvanceTests(ApiTestFixture fixture)
{
    private HttpClient Client => fixture.AdminClient;

    private async Task<Guid> NewRoomTypeIdAsync()
    {
        var roomType = await (await Client.PostJsonAsync("/api/hotel/room-types", new
        {
            name = ApiTestFixture.Unique("Advance Type"),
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

    private async Task<Guid> NewGuestIdAsync()
    {
        var guest = await (await Client.PostJsonAsync("/api/hotel/guests", new
        {
            guestName = ApiTestFixture.Unique("Advance Guest"),
            phone = "9800000001",
            isVip = false,
            isDoNotRent = false,
            loyaltyPoints = 0,
            isActive = true,
        })).ReadAsAsync<GuestDto>();
        return guest.Id;
    }

    private async Task<ReservationDto> NewBookingAsync(decimal? advance = null)
    {
        var roomTypeId = await NewRoomTypeIdAsync();
        var guestId = await NewGuestIdAsync();
        return await (await Client.PostJsonAsync("/api/hotel/reservations", new
        {
            guestId,
            arrivalDate = DateOnly.FromDateTime(DateTime.Today.AddDays(1)).ToString("yyyy-MM-dd"),
            departureDate = DateOnly.FromDateTime(DateTime.Today.AddDays(3)).ToString("yyyy-MM-dd"),
            adults = 2,
            children = 0,
            source = "Phone",
            status = "Confirmed",
            advanceAmount = advance ?? 0m,
            rooms = new[] { new { roomTypeId, nightlyRate = 1000m } },
        })).ReadAsAsync<ReservationDto>();
    }

    [Fact]
    public async Task Taking_an_advance_records_the_tender_and_moves_the_running_total()
    {
        var booking = await NewBookingAsync();
        Assert.Equal(0m, booking.AdvanceAmount);

        var taken = await (await Client.PostJsonAsync($"/api/hotel/reservations/{booking.Id}/advances",
            new { paymentMode = "Cash", amount = 3000m })).ReadAsAsync<ReservationDto>();
        Assert.Equal(3000m, taken.AdvanceAmount);

        var second = await (await Client.PostJsonAsync($"/api/hotel/reservations/{booking.Id}/advances",
            new { paymentMode = "Qr", amount = 2000m, reference = "TXN-77" })).ReadAsAsync<ReservationDto>();
        Assert.Equal(5000m, second.AdvanceAmount);

        var entries = await Client.GetJsonAsync<List<ReservationPaymentDto>>($"/api/hotel/reservations/{booking.Id}/advances");
        Assert.Equal(2, entries!.Count);
        Assert.Contains(entries, e => e.PaymentMode == "Cash" && e.Amount == 3000m);
        Assert.Contains(entries, e => e.PaymentMode == "Qr" && e.Amount == 2000m && e.Reference == "TXN-77");

        // The booking itself now reports the collected total, which is what
        // check-in snapshots onto the folio.
        var reloaded = await Client.GetJsonAsync<ReservationDto>($"/api/hotel/reservations/{booking.Id}");
        Assert.Equal(5000m, reloaded!.AdvanceAmount);
    }

    [Fact]
    public async Task Removing_one_entry_takes_back_exactly_its_own_amount()
    {
        var booking = await NewBookingAsync();
        await Client.PostJsonAsync($"/api/hotel/reservations/{booking.Id}/advances", new { paymentMode = "Cash", amount = 3000m });
        var second = await (await Client.PostJsonAsync($"/api/hotel/reservations/{booking.Id}/advances",
            new { paymentMode = "Card", amount = 2000m })).ReadAsAsync<ReservationDto>();

        var entries = await Client.GetJsonAsync<List<ReservationPaymentDto>>($"/api/hotel/reservations/{booking.Id}/advances");
        var cardEntry = Assert.Single(entries!, e => e.PaymentMode == "Card");

        var afterRemove = await (await Client.DeleteAsync($"/api/hotel/reservations/{booking.Id}/advances/{cardEntry.Id}"))
            .ReadAsAsync<ReservationDto>();
        Assert.Equal(3000m, afterRemove.AdvanceAmount);

        var remaining = await Client.GetJsonAsync<List<ReservationPaymentDto>>($"/api/hotel/reservations/{booking.Id}/advances");
        Assert.Single(remaining!, e => e.PaymentMode == "Cash");
        Assert.DoesNotContain(remaining!, e => e.Id == cardEntry.Id);
        Assert.Equal(3000m, afterRemove.AdvanceAmount);
        Assert.NotEqual(second.Id, Guid.Empty);
    }

    [Fact]
    public async Task An_edit_cannot_overwrite_collected_advance_money()
    {
        var booking = await NewBookingAsync();
        await Client.PostJsonAsync($"/api/hotel/reservations/{booking.Id}/advances", new { paymentMode = "Cash", amount = 4000m });

        // The operator "saves" the form with a different typed advance — the
        // collected total must survive, because that is the money held.
        var roomTypeId = await NewRoomTypeIdAsync();
        var update = await Client.PutJsonAsync($"/api/hotel/reservations/{booking.Id}", new
        {
            guestId = booking.GuestId,
            arrivalDate = booking.ArrivalDate.ToString("yyyy-MM-dd"),
            departureDate = booking.DepartureDate.ToString("yyyy-MM-dd"),
            adults = 2,
            children = 0,
            source = booking.Source,
            status = booking.Status,
            advanceAmount = 9999m,
            rooms = new[] { new { roomTypeId, nightlyRate = 1200m } },
        });
        Assert.Equal(HttpStatusCode.OK, update.StatusCode);

        var reloaded = await Client.GetJsonAsync<ReservationDto>($"/api/hotel/reservations/{booking.Id}");
        Assert.Equal(4000m, reloaded!.AdvanceAmount);
    }

    [Fact]
    public async Task A_cancelled_booking_refuses_new_advances()
    {
        var booking = await NewBookingAsync();
        var cancel = await Client.PatchJsonAsync($"/api/hotel/reservations/{booking.Id}/status", new { status = "Cancelled" });
        Assert.Equal(HttpStatusCode.OK, cancel.StatusCode);

        var attempt = await Client.PostJsonAsync($"/api/hotel/reservations/{booking.Id}/advances",
            new { paymentMode = "Cash", amount = 1000m });
        Assert.Equal(HttpStatusCode.BadRequest, attempt.StatusCode);
        Assert.Contains("advance", await attempt.Content.ReadAsStringAsync(), StringComparison.OrdinalIgnoreCase);

        var entries = await Client.GetJsonAsync<List<ReservationPaymentDto>>($"/api/hotel/reservations/{booking.Id}/advances");
        Assert.Empty(entries!);
    }
}
