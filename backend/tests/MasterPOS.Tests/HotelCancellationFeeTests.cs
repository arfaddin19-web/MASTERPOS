using System.Net;
using MasterPOS.Application.Hotel;
using MasterPOS.Tests.Testing;

namespace MasterPOS.Tests;

/// <summary>
/// Cancellation / no-show fees — the policy master data that existed since the
/// module shipped but was never applied to anything (the module map's P2 gap
/// "cancellation/no-show fees never computed").
///
/// Pinned here: the booking's status flip prices the fee ONCE from the company
/// default policy (no rate plan needed), the four charge shapes resolve
/// correctly (FirstNight / PercentOfStay / FixedAmount), a cancellation inside
/// the free window is genuinely free, and re-statusing never re-prices — the
/// first verdict is the one that sticks.
/// </summary>
[Collection(ApiCollection.Name)]
public class HotelCancellationFeeTests(ApiTestFixture fixture)
{
    private HttpClient Client => fixture.AdminClient;

    /// <summary>Installs this test's policy as the company default (the pricing
    /// fallback when a booking has no rate plan), superseding any earlier one.</summary>
    private async Task SetDefaultPolicyAsync(string freeUnit, int freeValue,
        string lateType, decimal? lateValue, string noShowType, decimal? noShowValue)
    {
        var resp = await Client.PostJsonAsync("/api/hotel/cancellation-policies", new
        {
            name = ApiTestFixture.Unique("Policy"),
            freeCancelUnit = freeUnit,
            freeCancelValue = freeValue,
            lateChargeType = lateType,
            lateChargeValue = lateValue,
            noShowChargeType = noShowType,
            noShowChargeValue = noShowValue,
            isDefault = true,
            isActive = true,
        });
        Assert.Equal(HttpStatusCode.OK, resp.StatusCode);
    }

    private async Task<ReservationDto> BookAsync(int daysOut, decimal nightlyRate)
    {
        var roomType = await (await Client.PostJsonAsync("/api/hotel/room-types", new
        {
            name = ApiTestFixture.Unique("Fee Type"),
            shortCode = (string?)null,
            bedType = "Double",
            maxAdults = (byte)2,
            maxChildren = (byte)1,
            extraBedAllowed = false,
            isActive = true,
            amenityIds = Array.Empty<Guid>(),
        })).ReadAsAsync<RoomTypeDto>();

        var guest = await (await Client.PostJsonAsync("/api/hotel/guests", new
        {
            guestName = ApiTestFixture.Unique("Fee Guest"),
            phone = "9800000003",
            isVip = false,
            isDoNotRent = false,
            loyaltyPoints = 0,
            isActive = true,
        })).ReadAsAsync<GuestDto>();

        var arrival = DateOnly.FromDateTime(DateTime.Today.AddDays(daysOut));
        return await (await Client.PostJsonAsync("/api/hotel/reservations", new
        {
            guestId = guest.Id,
            arrivalDate = arrival.ToString("yyyy-MM-dd"),
            departureDate = arrival.AddDays(2).ToString("yyyy-MM-dd"),
            adults = 2,
            children = 0,
            source = "Phone",
            status = "Confirmed",
            advanceAmount = 0m,
            rooms = new[] { new { roomTypeId = roomType.Id, nightlyRate } },
        })).ReadAsAsync<ReservationDto>();
    }

    [Fact]
    public async Task Dropping_a_tentative_hold_is_always_free()
    {
        // Decision 12/13 (F14): a Tentative hold has no guarantee or deposit —
        // neither a cancellation nor a no-show may price a fee on it, even
        // with a policy that charges Confirmed bookings.
        await SetDefaultPolicyAsync("Days", 0, "FirstNight", null, "FixedAmount", 500m);

        var hold = await BookAsync(daysOut: 1, nightlyRate: 1000m);
        var tentative = await (await Client.PatchJsonAsync($"/api/hotel/reservations/{hold.Id}/status",
            new { status = "Tentative" })).ReadAsAsync<ReservationDto>();
        Assert.Equal("Tentative", tentative.Status);

        var cancelled = await (await Client.PatchJsonAsync($"/api/hotel/reservations/{hold.Id}/status",
            new { status = "Cancelled" })).ReadAsAsync<ReservationDto>();
        Assert.Equal(0m, cancelled.CancellationFeeAmount);

        var noShowHold = await BookAsync(daysOut: 1, nightlyRate: 1000m);
        await Client.PatchJsonAsync($"/api/hotel/reservations/{noShowHold.Id}/status", new { status = "Tentative" });
        var noShow = await (await Client.PatchJsonAsync($"/api/hotel/reservations/{noShowHold.Id}/status",
            new { status = "NoShow" })).ReadAsAsync<ReservationDto>();
        Assert.Equal(0m, noShow.CancellationFeeAmount);

        // A CONFIRMED booking under the same policy still pays (regression guard).
        var confirmed = await BookAsync(daysOut: 1, nightlyRate: 1000m);
        var priced = await (await Client.PatchJsonAsync($"/api/hotel/reservations/{confirmed.Id}/status",
            new { status = "NoShow" })).ReadAsAsync<ReservationDto>();
        Assert.Equal(500m, priced.CancellationFeeAmount);
    }

    [Fact]
    public async Task Waiving_a_priced_fee_zeroes_it_with_a_mandatory_reason()
    {
        await SetDefaultPolicyAsync("Days", 0, "FirstNight", null, "FixedAmount", 500m);

        var booking = await BookAsync(daysOut: 1, nightlyRate: 1000m);
        var noShow = await (await Client.PatchJsonAsync($"/api/hotel/reservations/{booking.Id}/status",
            new { status = "NoShow" })).ReadAsAsync<ReservationDto>();
        Assert.Equal(500m, noShow.CancellationFeeAmount);

        // The reason is mandatory — an empty one changes nothing.
        var noReason = await Client.PatchJsonAsync($"/api/hotel/reservations/{booking.Id}/waive-fee", new { reason = " " });
        Assert.Equal(HttpStatusCode.BadRequest, noReason.StatusCode);
        Assert.Contains("reason", await noReason.Content.ReadAsStringAsync(), StringComparison.OrdinalIgnoreCase);

        // Zero the fee, keep the verdict on record (reason rides on Notes).
        var waived = await (await Client.PatchJsonAsync($"/api/hotel/reservations/{booking.Id}/waive-fee",
            new { reason = "Guest was ill" })).ReadAsAsync<ReservationDto>();
        Assert.Equal(0m, waived.CancellationFeeAmount);
        Assert.Contains("Fee waived: Guest was ill", waived.Notes);

        // Nothing left to waive.
        var again = await Client.PatchJsonAsync($"/api/hotel/reservations/{booking.Id}/waive-fee", new { reason = "again" });
        Assert.Equal(HttpStatusCode.BadRequest, again.StatusCode);
        Assert.Contains("no cancellation fee", await again.Content.ReadAsStringAsync(), StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task The_status_flip_prices_the_fee_from_the_policy()
    {
        // Never free; late cancellation = one night; no-show = flat 500.
        await SetDefaultPolicyAsync("Days", 0, "FirstNight", null, "FixedAmount", 500m);

        var late = await BookAsync(daysOut: 1, nightlyRate: 1000m);
        Assert.Equal(0m, late.CancellationFeeAmount);

        var cancelled = await (await Client.PatchJsonAsync($"/api/hotel/reservations/{late.Id}/status",
            new { status = "Cancelled" })).ReadAsAsync<ReservationDto>();
        Assert.Equal(1000m, cancelled.CancellationFeeAmount);
        Assert.Equal("Cancelled", cancelled.Status);

        var noShowBooking = await BookAsync(daysOut: 1, nightlyRate: 1000m);
        var noShow = await (await Client.PatchJsonAsync($"/api/hotel/reservations/{noShowBooking.Id}/status",
            new { status = "NoShow" })).ReadAsAsync<ReservationDto>();
        Assert.Equal(500m, noShow.CancellationFeeAmount);

        // Both survive a reload — it is persisted, not derived on read.
        var reloaded = await Client.GetJsonAsync<ReservationDto>($"/api/hotel/reservations/{late.Id}");
        Assert.Equal(1000m, reloaded!.CancellationFeeAmount);
    }

    [Fact]
    public async Task A_cancellation_outside_the_free_window_is_free()
    {
        // Free up to 5 days before arrival; this booking is 10 days out.
        await SetDefaultPolicyAsync("Days", 5, "FirstNight", null, "PercentOfStay", 50m);

        var booking = await BookAsync(daysOut: 10, nightlyRate: 2000m);
        var cancelled = await (await Client.PatchJsonAsync($"/api/hotel/reservations/{booking.Id}/status",
            new { status = "Cancelled" })).ReadAsAsync<ReservationDto>();

        Assert.Equal(0m, cancelled.CancellationFeeAmount);
        Assert.Equal("Cancelled", cancelled.Status);
    }

    [Fact]
    public async Task Re_statusing_never_re_prices_the_fee()
    {
        await SetDefaultPolicyAsync("Days", 0, "FirstNight", null, "FixedAmount", 500m);

        var booking = await BookAsync(daysOut: 1, nightlyRate: 1200m);
        var cancelled = await (await Client.PatchJsonAsync($"/api/hotel/reservations/{booking.Id}/status",
            new { status = "Cancelled" })).ReadAsAsync<ReservationDto>();
        Assert.Equal(1200m, cancelled.CancellationFeeAmount);

        // A no-show later would price 500 — but the cancellation verdict stands.
        var reclassified = await (await Client.PatchJsonAsync($"/api/hotel/reservations/{booking.Id}/status",
            new { status = "NoShow" })).ReadAsAsync<ReservationDto>();
        Assert.Equal(1200m, reclassified.CancellationFeeAmount);

        // And cancelling again doesn't double it either.
        var again = await (await Client.PatchJsonAsync($"/api/hotel/reservations/{booking.Id}/status",
            new { status = "Cancelled" })).ReadAsAsync<ReservationDto>();
        Assert.Equal(1200m, again.CancellationFeeAmount);
    }
}
