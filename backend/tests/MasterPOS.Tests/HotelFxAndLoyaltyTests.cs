using System.Net;
using MasterPOS.Application.Hotel;
using MasterPOS.Application.Masters;
using MasterPOS.Tests.Testing;

namespace MasterPOS.Tests;

/// <summary>
/// The two behaviours that existed as master data only:
///
/// 1. FX — a rate plan priced in a foreign guest category's currency must land
///    on the stay in BASE money (the night audit, the folio and every report
///    are base-denominated). Converted at check-in with the rate on-or-before
///    the arrival date, and a booking with no rate at all refuses to check in
///    rather than posting a foreign number as if it were rupees.
/// 2. Loyalty — a folio payment accrues points to the stay's guest at the
///    company's default (Silver) earn rate, exactly as a POS sale accrues to a
///    member; a zero rate disables it.
/// </summary>
[Collection(ApiCollection.Name)]
public class HotelFxAndLoyaltyTests(ApiTestFixture fixture)
{
    private HttpClient Client => fixture.AdminClient;

    private async Task<Guid> EnsureBaseCurrencyAsync()
    {
        var currencies = await Client.GetJsonAsync<List<CurrencyDto>>("/api/hotel/currencies?activeOnly=false");
        var baseCurrency = currencies!.FirstOrDefault(c => c.IsBaseCurrency);
        if (baseCurrency is not null) return baseCurrency.Id;

        var created = await (await Client.PostJsonAsync("/api/hotel/currencies", new
        {
            code = "NPR",
            name = "Nepalese Rupee",
            symbol = "Rs",
            decimalPlaces = (byte)2,
            isBaseCurrency = true,
            isActive = true,
        })).ReadAsAsync<CurrencyDto>();
        return created.Id;
    }

    /// <summary>Currencies are unique per company and this suite shares one
    /// database, so a re-run must REUSE what a previous run created rather than
    /// failing the unique index.</summary>
    private async Task<Guid> EnsureCurrencyAsync(string code)
    {
        var list = await Client.GetJsonAsync<List<CurrencyDto>>("/api/hotel/currencies?activeOnly=false");
        var existing = list!.FirstOrDefault(c => c.Code.Equals(code, StringComparison.OrdinalIgnoreCase));
        if (existing is not null) return existing.Id;

        var created = await (await Client.PostJsonAsync("/api/hotel/currencies", new
        {
            code,
            name = code,
            symbol = code,
            decimalPlaces = (byte)2,
            isBaseCurrency = false,
            isActive = true,
        })).ReadAsAsync<CurrencyDto>();
        return created.Id;
    }

    /// <summary>Reuses an existing category on that currency (names are unique
    /// per company), creating one only when the currency has none.</summary>
    private async Task<Guid> EnsureGuestCategoryAsync(Guid currencyId)
    {
        var list = await Client.GetJsonAsync<List<GuestCategoryDto>>("/api/hotel/guest-categories?activeOnly=false");
        var existing = list!.FirstOrDefault(c => c.CurrencyId == currencyId);
        if (existing is not null) return existing.Id;

        var created = await (await Client.PostJsonAsync("/api/hotel/guest-categories", new
        {
            name = ApiTestFixture.Unique("Foreign"),
            currencyId,
            isActive = true,
        })).ReadAsAsync<GuestCategoryDto>();
        return created.Id;
    }

    private async Task EnterRateAsync(Guid currencyId, DateOnly date, decimal published)
    {
        var resp = await Client.PostJsonAsync("/api/hotel/exchange-rates", new
        {
            currencyId,
            rateDate = date.ToString("yyyy-MM-dd"),
            publishedRate = published,
            marginPercent = 0m,
            rateSource = "Manual",
        });
        Assert.Equal(HttpStatusCode.OK, resp.StatusCode);
    }

    /// <summary>Room type + room + guest + a booking, so each test owns its
    /// whole chain (no rate is entered here — that is each test's business).</summary>
    private async Task<(ReservationDto Reservation, Guid RoomId, Guid GuestId, DateOnly Departure)> NewBookingAsync(
        Guid? guestCategoryId, decimal nightlyRate)
    {
        var roomType = await (await Client.PostJsonAsync("/api/hotel/room-types", new
        {
            name = ApiTestFixture.Unique("Fx Type"),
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
            roomNumber = ApiTestFixture.Unique("FX"),
            roomTypeId = roomType.Id,
            isSmoking = false,
            isActive = true,
        })).ReadAsAsync<RoomDto>();

        var guest = await (await Client.PostJsonAsync("/api/hotel/guests", new
        {
            guestName = ApiTestFixture.Unique("Fx Guest"),
            phone = "9800000004",
            isVip = false,
            isDoNotRent = false,
            loyaltyPoints = 0,
            isActive = true,
        })).ReadAsAsync<GuestDto>();

        var arrival = DateOnly.FromDateTime(DateTime.Today.AddDays(3));
        var departure = arrival.AddDays(2);
        var reservation = await (await Client.PostJsonAsync("/api/hotel/reservations", new
        {
            guestId = guest.Id,
            guestCategoryId,
            arrivalDate = arrival.ToString("yyyy-MM-dd"),
            departureDate = departure.ToString("yyyy-MM-dd"),
            adults = 2,
            children = 0,
            source = "Online",
            status = "Confirmed",
            advanceAmount = 0m,
            rooms = new[] { new { roomTypeId = roomType.Id, nightlyRate } },
        })).ReadAsAsync<ReservationDto>();

        return (reservation, room.Id, guest.Id, departure);
    }

    private async Task<RoomStayDto> CheckInAsync(Guid roomId, Guid guestId, Guid reservationId, DateOnly departure) =>
        await (await Client.PostJsonAsync("/api/hotel/front-desk/check-in", new
        {
            roomId,
            guestId,
            reservationId,
            expectedCheckOut = departure.ToString("yyyy-MM-dd"),
        })).ReadAsAsync<RoomStayDto>();

    [Fact]
    public async Task A_foreign_currency_booking_lands_on_the_stay_in_base_money()
    {
        await EnsureBaseCurrencyAsync();
        var usd = await EnsureCurrencyAsync("USD");
        var category = await EnsureGuestCategoryAsync(usd);
        var (reservation, roomId, guestId, departure) = await NewBookingAsync(category, nightlyRate: 100m);

        var arrival = reservation.ArrivalDate;
        // 1 USD = 133.00 base on the arrival date (0% margin → applied = published).
        await EnterRateAsync(usd, arrival, 133m);

        var stay = await CheckInAsync(roomId, guestId, reservation.Id, departure);

        var folio = await Client.GetJsonAsync<FolioDto>($"/api/hotel/folios/stay/{stay.Id}");
        Assert.Equal(13300m, folio!.NightlyRate); // 100 USD × 133
    }

    [Fact]
    public async Task A_booking_whose_currency_has_no_rate_refuses_to_check_in()
    {
        await EnsureBaseCurrencyAsync();
        var eur = await EnsureCurrencyAsync("EUR"); // deliberately no rates entered
        var category = await EnsureGuestCategoryAsync(eur);
        var (reservation, roomId, guestId, departure) = await NewBookingAsync(category, nightlyRate: 50m);

        var refused = await Client.PostJsonAsync("/api/hotel/front-desk/check-in", new
        {
            roomId,
            guestId,
            reservationId = reservation.Id,
            expectedCheckOut = departure.ToString("yyyy-MM-dd"),
        });

        Assert.Equal(HttpStatusCode.BadRequest, refused.StatusCode);
        Assert.Contains("No exchange rate", await refused.Content.ReadAsStringAsync(), StringComparison.OrdinalIgnoreCase);

        // Nothing was written: the booking is still only Confirmed.
        var reloaded = await Client.GetJsonAsync<ReservationDto>($"/api/hotel/reservations/{reservation.Id}");
        Assert.Equal("Confirmed", reloaded!.Status);
        Assert.Null(reloaded.StayId);
    }

    [Fact]
    public async Task A_folio_payment_accrues_loyalty_points_to_the_guest()
    {
        await EnsureBaseCurrencyAsync();

        // Pin the earn rate, and put the scheme back afterwards so any other
        // suite that reads it sees what it saw before.
        var before = await Client.GetJsonAsync<LoyaltySettingsDto>("/api/masters/loyalty-settings");
        Assert.NotNull(before);
        const decimal earnRate = 100m; // 1 point per Rs. 100
        var scheme = (LoyaltySettingsDto before, decimal silver) => new
        {
            silverEarnRate = silver,
            goldEarnRate = before.GoldEarnRate,
            platinumEarnRate = before.PlatinumEarnRate,
            silverRedeemRsPerPoint = before.SilverRedeemRsPerPoint,
            goldRedeemRsPerPoint = before.GoldRedeemRsPerPoint,
            platinumRedeemRsPerPoint = before.PlatinumRedeemRsPerPoint,
        };
        var saved = await Client.PutJsonAsync("/api/masters/loyalty-settings", scheme(before, earnRate));
        Assert.Equal(HttpStatusCode.OK, saved.StatusCode);

        try
        {
            var (reservation, roomId, guestId, departure) = await NewBookingAsync(guestCategoryId: null, nightlyRate: 1000m);
            var stay = await CheckInAsync(roomId, guestId, reservation.Id, departure);
            var folio = await Client.GetJsonAsync<FolioDto>($"/api/hotel/folios/stay/{stay.Id}");

            var charged = await Client.PostJsonAsync($"/api/hotel/folios/{folio!.Id}/charges", new
            {
                chargeType = "Room",
                description = "Room night",
                quantity = 1,
                unitPrice = 1000m,
            });
            Assert.Equal(HttpStatusCode.OK, charged.StatusCode);

            var payment = await Client.PostJsonAsync($"/api/hotel/folios/{folio.Id}/payments", new
            {
                paymentMode = "Cash",
                amount = 1000m,
            });
            Assert.Equal(HttpStatusCode.OK, payment.StatusCode);

            var guest = await Client.GetJsonAsync<GuestDto>($"/api/hotel/guests/{guestId}");
            Assert.Equal(10m, guest!.LoyaltyPoints); // Rs. 1000 at 1 pt per Rs. 100

            // The money landed: the bill is paid in full.
            var after = await Client.GetJsonAsync<FolioDto>($"/api/hotel/folios/stay/{stay.Id}");
            Assert.Equal(1000m, after!.Payments.Sum(p => p.Amount));
            Assert.Equal(0m, after.Balance);
        }
        finally
        {
            await Client.PutJsonAsync("/api/masters/loyalty-settings", scheme(before, before.SilverEarnRate));
        }
    }
}
