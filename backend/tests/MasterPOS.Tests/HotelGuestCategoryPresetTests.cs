using System.Net;
using MasterPOS.Application.Hotel;
using MasterPOS.Tests.Testing;

namespace MasterPOS.Tests;

/// <summary>
/// Guest-category presets + nationality mapping (parked item 2, decided
/// 12/15/2026):
/// <list type="bullet">
/// <item><b>POST guest-categories/presets</b> seeds DOMESTIC (NPR), SAARC
/// (NPR) and INTERNATIONAL (USD — the currency is created when absent)
/// <b>idempotently by Code</b>: a second run returns the SAME three rows,
/// never duplicates;</item>
/// <item>a booking that leaves the category <b>blank</b> picks one from the
/// guest's nationality — Indian → SAARC, Nepali → DOMESTIC, German →
/// INTERNATIONAL, blank → nothing;</item>
/// <item>an <b>explicit</b> category always beats the nationality, and a
/// duplicate preset code is refused.</item>
/// </list>
/// The fixture database is SHARED across runs, so every assertion is
/// code-scoped (find by Code — never a raw count of all categories).
/// </summary>
[Collection(ApiCollection.Name)]
public class HotelGuestCategoryPresetTests(ApiTestFixture fixture)
{
    private HttpClient Client => fixture.AdminClient;

    /// <summary>Runs the presets endpoint (idempotent) and returns the full
    /// category list it hands back.</summary>
    private async Task<List<GuestCategoryDto>> PresetsAsync()
    {
        var resp = await Client.PostJsonAsync("/api/hotel/guest-categories/presets", new { });
        Assert.Equal(HttpStatusCode.OK, resp.StatusCode);
        return (await resp.ReadAsAsync<List<GuestCategoryDto>>())!;
    }

    private static GuestCategoryDto ByCode(IEnumerable<GuestCategoryDto> list, string code)
        => list.Single(c => c.Code == code);

    /// <summary>A guest carrying the given nationality (null = field left
    /// empty).</summary>
    private async Task<Guid> GuestAsync(string? nationality)
    {
        var guest = await (await Client.PostJsonAsync("/api/hotel/guests", new
        {
            guestName = ApiTestFixture.Unique("Nat Guest"),
            phone = "9800000152",
            nationality,
            isVip = false,
            isDoNotRent = false,
            loyaltyPoints = 0,
            isActive = true,
        })).ReadAsAsync<GuestDto>();
        return guest!.Id;
    }

    /// <summary>Books a Confirmed reservation for the guest with NO explicit
    /// category — the mapper's chance to fire.</summary>
    private async Task<ReservationDto> BookAsync(Guid guestId, Guid? guestCategoryId)
    {
        var roomType = await (await Client.PostJsonAsync("/api/hotel/room-types", new
        {
            name = ApiTestFixture.Unique("Preset Type"),
            shortCode = (string?)null,
            bedType = "Double",
            maxAdults = (byte)2,
            maxChildren = (byte)1,
            extraBedAllowed = false,
            isActive = true,
            amenityIds = Array.Empty<Guid>(),
        })).ReadAsAsync<RoomTypeDto>();

        var arrival = DateOnly.FromDateTime(DateTime.Today.AddDays(1));
        return await (await Client.PostJsonAsync("/api/hotel/reservations", new
        {
            guestId,
            guestCategoryId,
            arrivalDate = arrival.ToString("yyyy-MM-dd"),
            departureDate = arrival.AddDays(2).ToString("yyyy-MM-dd"),
            adults = 2,
            children = 0,
            source = "WalkIn",
            status = "Confirmed",
            advanceAmount = 0m,
            rooms = new[] { new { roomTypeId = roomType.Id, nightlyRate = 1000m } },
        })).ReadAsAsync<ReservationDto>();
    }

    [Fact]
    public async Task Presets_seed_the_three_categories_idempotently_by_code()
    {
        var first = await PresetsAsync();

        // Exactly one of each code exists (code-scoped: safe on a shared DB).
        var domestic = ByCode(first, "DOMESTIC");
        var saarc = ByCode(first, "SAARC");
        var international = ByCode(first, "INTERNATIONAL");

        // Currency rules: domestic + SAARC quote NPR, international USD —
        // and the USD currency was created on demand if the company had none.
        Assert.Equal("NPR", domestic.CurrencyCode);
        Assert.Equal("NPR", saarc.CurrencyCode);
        Assert.Equal("USD", international.CurrencyCode);
        var currencies = await Client.GetJsonAsync<List<CurrencyDto>>("/api/hotel/currencies?activeOnly=false");
        Assert.Contains(currencies!, c => c.Code == "NPR");
        Assert.Contains(currencies!, c => c.Code == "USD");

        // Second run: the SAME three rows come back — nothing duplicated.
        var second = await PresetsAsync();
        Assert.Equal(domestic.Id, ByCode(second, "DOMESTIC").Id);
        Assert.Equal(saarc.Id, ByCode(second, "SAARC").Id);
        Assert.Equal(international.Id, ByCode(second, "INTERNATIONAL").Id);
        Assert.Equal(3, second.Count(c => c.Code is "DOMESTIC" or "SAARC" or "INTERNATIONAL"));

        // A hand-made category may not steal a preset code.
        var dup = await Client.PostJsonAsync("/api/hotel/guest-categories", new
        {
            name = ApiTestFixture.Unique("Code Thief"),
            code = "SAARC",
            currencyId = domestic.CurrencyId,
            isActive = true,
        });
        Assert.Equal(HttpStatusCode.BadRequest, dup.StatusCode);
        Assert.Contains("code", await dup.Content.ReadAsStringAsync(), StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task Blank_category_reshapes_itself_from_the_guest_nationality()
    {
        var presets = await PresetsAsync();
        var domestic = ByCode(presets, "DOMESTIC");
        var saarc = ByCode(presets, "SAARC");
        var international = ByCode(presets, "INTERNATIONAL");

        // Indian → SAARC, Nepali → DOMESTIC, German → INTERNATIONAL.
        var indian = await BookAsync(await GuestAsync("Indian"), null);
        Assert.Equal(saarc.Id, indian.GuestCategoryId);

        var nepali = await BookAsync(await GuestAsync("Nepali"), null);
        Assert.Equal(domestic.Id, nepali.GuestCategoryId);

        var german = await BookAsync(await GuestAsync("German"), null);
        Assert.Equal(international.Id, german.GuestCategoryId);

        // Blank nationality maps to NOTHING — pricing a guest as foreign
        // because the desk left a field empty would be a money error.
        var noNationality = await BookAsync(await GuestAsync(null), null);
        Assert.Null(noNationality.GuestCategoryId);

        // An explicit choice always beats the nationality.
        var explicitChoice = await BookAsync(await GuestAsync("Indian"), domestic.Id);
        Assert.Equal(domestic.Id, explicitChoice.GuestCategoryId);
    }
}
