using System.Net;
using MasterPOS.Application.Hotel;
using MasterPOS.Tests.Testing;

namespace MasterPOS.Tests;

/// <summary>
/// Masters CRUD — the punch list's other "thin" area. Every other hotel test
/// uses these masters as HELPERS (create a room type, price a plan) but their
/// own edit / deactivate / duplicate-refusal / generator paths were never
/// pinned:
/// <list type="bullet">
/// <item>floor blocks, rooms, amenities and room types round-trip through
/// update + active-toggle, and every duplicate-name/number guard refuses
/// with a 400 instead of a 500;</item>
/// <item>the bulk room generator creates exactly the requested run, skips
/// numbers it already has (re-running is a no-op, not a duplicate-key
/// crash), and its from/to/range/reference guards refuse;</item>
/// <item>currencies edit and refuse a second currency with the same code;
/// exchange rates upsert per date, refuse the base currency and bad
/// numbers, and — the path wired in the 12/2 push but never tested —
/// <b>DELETE removes a rate and frees its date for re-entry</b>;</item>
/// <item>cancellation-policy and rate-plan <b>default switching</b>: the
/// new default clears the old one (never two defaults), and a new rate plan
/// can take the default slot.</item>
/// </list>
/// Runs on the SHARED fixture database: every name is unique per run and the
/// one piece of shared state this class mutates (the default rate plan) is
/// restored in a <c>finally</c> so the booking-engine tests keep finding
/// exactly one default.
/// </summary>
[Collection(ApiCollection.Name)]
public class HotelMastersCrudTests(ApiTestFixture fixture)
{
    private HttpClient Client => fixture.AdminClient;

    private async Task<RoomTypeDto> CreateRoomTypeAsync(string label) =>
        await (await Client.PostJsonAsync("/api/hotel/room-types", new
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

    private static async Task AssertBadRequest(HttpResponseMessage response, string contains)
    {
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Contains(contains, await response.Content.ReadAsStringAsync(), StringComparison.OrdinalIgnoreCase);
    }

    // ---- floor blocks + rooms + the bulk generator ------------------------

    [Fact]
    public async Task Floor_blocks_and_rooms_round_trip_and_the_generator_is_guarded()
    {
        var roomType = await CreateRoomTypeAsync("CR Type");

        // Floor block: create → rename → duplicate refuses.
        var block = await (await Client.PostJsonAsync("/api/hotel/floor-blocks", new
        {
            name = ApiTestFixture.Unique("CR Floor"),
            isActive = true,
        })).ReadAsAsync<FloorBlockDto>();
        var renamed = await (await Client.PutJsonAsync($"/api/hotel/floor-blocks/{block.Id}", new
        {
            name = ApiTestFixture.Unique("CR Floor Renamed"),
            isActive = true,
        })).ReadAsAsync<FloorBlockDto>();
        Assert.NotEqual(block.Name, renamed.Name);
        await AssertBadRequest(
            await Client.PostJsonAsync("/api/hotel/floor-blocks", new { name = renamed.Name, isActive = true }),
            "already exists");

        // Room: create (on the renamed block) → duplicate number refuses →
        // update moves it off the block and flips smoking.
        var roomNumber = ApiTestFixture.Unique("CR");
        var room = await (await Client.PostJsonAsync("/api/hotel/rooms", new
        {
            roomNumber,
            roomTypeId = roomType.Id,
            floorBlockId = block.Id,
            isSmoking = false,
            notes = "first",
            isActive = true,
        })).ReadAsAsync<RoomDto>();
        Assert.Equal(renamed.Name, room.FloorBlockName);

        await AssertBadRequest(
            await Client.PostJsonAsync("/api/hotel/rooms", new { roomNumber, roomTypeId = roomType.Id, isSmoking = false, isActive = true }),
            "already exists");

        var updated = await (await Client.PutJsonAsync($"/api/hotel/rooms/{room.Id}", new
        {
            roomNumber,
            roomTypeId = roomType.Id,
            floorBlockId = (Guid?)null,
            isSmoking = true,
            notes = "smoker",
            isActive = true,
        })).ReadAsAsync<RoomDto>();
        Assert.True(updated.IsSmoking);
        Assert.Null(updated.FloorBlockId);

        // Generator: exactly the requested run, under a unique prefix so the
        // shared database can never collide with an earlier run's numbers.
        var prefix = "GM" + Guid.NewGuid().ToString("N")[..4];
        var gen = await (await Client.PostJsonAsync("/api/hotel/rooms/generate", new
        {
            fromNumber = 9001,
            toNumber = 9003,
            roomTypeId = roomType.Id,
            floorBlockId = block.Id,
            prefix,
        })).ReadAsAsync<GenResponse>();
        Assert.Equal(3, gen.RoomsCreated);

        var generated = await Client.GetJsonAsync<List<RoomDto>>($"/api/hotel/rooms?roomTypeId={roomType.Id}&activeOnly=false");
        Assert.Contains(generated!, r => r.RoomNumber == $"{prefix}9001");
        Assert.Contains(generated!, r => r.RoomNumber == $"{prefix}9003");

        // Re-running the same range creates NOTHING (existing numbers are
        // skipped — a bulk re-run must never hit the unique index).
        var rerun = await (await Client.PostJsonAsync("/api/hotel/rooms/generate", new
        {
            fromNumber = 9001,
            toNumber = 9003,
            roomTypeId = roomType.Id,
            floorBlockId = block.Id,
            prefix,
        })).ReadAsAsync<GenResponse>();
        Assert.Equal(0, rerun.RoomsCreated);

        // The generator's guards.
        await AssertBadRequest(
            await Client.PostJsonAsync("/api/hotel/rooms/generate", new { fromNumber = 10, toNumber = 5, roomTypeId = roomType.Id, prefix }),
            "From number");
        await AssertBadRequest(
            await Client.PostJsonAsync("/api/hotel/rooms/generate", new { fromNumber = 1, toNumber = 600, roomTypeId = roomType.Id, prefix }),
            "500");
        await AssertBadRequest(
            await Client.PostJsonAsync("/api/hotel/rooms/generate", new { fromNumber = 1, toNumber = 2, roomTypeId = roomType.Id, floorBlockId = Guid.NewGuid(), prefix }),
            "Floor/Block");

        // Deactivate round-trip: out of the active list, still visible with
        // activeOnly=false.
        var off = await Client.PatchJsonAsync($"/api/hotel/rooms/{room.Id}/active", new { isActive = false });
        Assert.Equal(HttpStatusCode.OK, off.StatusCode);
        var activeRooms = await Client.GetJsonAsync<List<RoomDto>>("/api/hotel/rooms?activeOnly=true");
        Assert.DoesNotContain(activeRooms!, r => r.Id == room.Id);
        var allRooms = await Client.GetJsonAsync<List<RoomDto>>("/api/hotel/rooms?activeOnly=false");
        Assert.Contains(allRooms!, r => r.Id == room.Id && !r.IsActive);
    }

    // ---- amenities + room types ------------------------------------------

    [Fact]
    public async Task Amenity_and_room_type_edit_and_deactivate_round_trip()
    {
        // Amenity: create → rename → duplicate refuses → deactivate →
        // reactivate.
        var amenity = await (await Client.PostJsonAsync("/api/hotel/amenities", new
        {
            name = ApiTestFixture.Unique("CR Amenity"),
        })).ReadAsAsync<AmenityDto>();
        var renamed = await (await Client.PutJsonAsync($"/api/hotel/amenities/{amenity.Id}", new
        {
            name = ApiTestFixture.Unique("CR Amenity Renamed"),
            isActive = true,
        })).ReadAsAsync<AmenityDto>();
        Assert.NotEqual(amenity.Name, renamed.Name);
        await AssertBadRequest(
            await Client.PostJsonAsync("/api/hotel/amenities", new { name = renamed.Name }),
            "already exists");

        var off = await Client.PatchJsonAsync($"/api/hotel/amenities/{amenity.Id}/active", new { isActive = false });
        Assert.Equal(HttpStatusCode.OK, off.StatusCode);
        var activeList = await Client.GetJsonAsync<List<AmenityDto>>("/api/hotel/amenities?activeOnly=true");
        Assert.DoesNotContain(activeList!, a => a.Id == amenity.Id);
        var backOn = await Client.PatchJsonAsync($"/api/hotel/amenities/{amenity.Id}/active", new { isActive = true });
        Assert.Equal(HttpStatusCode.OK, backOn.StatusCode);

        // Room type: create with the amenity attached → GET by id proves the
        // membership → PUT changes capacity → duplicate name refuses →
        // deactivate hides it from the active list.
        var roomType = await (await Client.PostJsonAsync("/api/hotel/room-types", new
        {
            name = ApiTestFixture.Unique("CR RT"),
            shortCode = (string?)null,
            bedType = "Double",
            maxAdults = (byte)2,
            maxChildren = (byte)1,
            extraBedAllowed = false,
            isActive = true,
            amenityIds = new[] { amenity.Id },
        })).ReadAsAsync<RoomTypeDto>();
        var fetched = await Client.GetJsonAsync<RoomTypeDto>($"/api/hotel/room-types/{roomType.Id}");
        Assert.Contains(fetched!.AmenityIds, id => id == amenity.Id);

        var edited = await (await Client.PutJsonAsync($"/api/hotel/room-types/{roomType.Id}", new
        {
            name = roomType.Name,
            shortCode = (string?)null,
            bedType = "Twin",
            maxAdults = (byte)4,
            maxChildren = (byte)2,
            extraBedAllowed = true,
            description = "edited by CRUD test",
            revenueAccountId = (Guid?)null,
            isActive = true,
            amenityIds = new[] { amenity.Id },
        })).ReadAsAsync<RoomTypeDto>();
        Assert.Equal((byte)4, edited.MaxAdults);
        Assert.Equal("Twin", edited.BedType);

        await AssertBadRequest(
            await Client.PostJsonAsync("/api/hotel/room-types", new
            {
                name = roomType.Name,
                shortCode = (string?)null,
                bedType = "Single",
                maxAdults = (byte)1,
                maxChildren = (byte)0,
                extraBedAllowed = false,
                isActive = true,
                amenityIds = Array.Empty<Guid>(),
            }),
            "already exists");

        var typeOff = await Client.PatchJsonAsync($"/api/hotel/room-types/{roomType.Id}/active", new { isActive = false });
        Assert.Equal(HttpStatusCode.OK, typeOff.StatusCode);
        var activeTypes = await Client.GetJsonAsync<List<RoomTypeDto>>("/api/hotel/room-types?activeOnly=true");
        Assert.DoesNotContain(activeTypes!, t => t.Id == roomType.Id);
    }

    // ---- currencies + exchange rates (incl. delete) -----------------------

    [Fact]
    public async Task Currency_edit_and_exchange_rate_lifecycle_including_delete()
    {
        // A non-base currency, reused across runs (codes are unique per
        // company on the shared database).
        var currencies = await Client.GetJsonAsync<List<CurrencyDto>>("/api/hotel/currencies?activeOnly=false");
        var code = FreeCurrencyCode(currencies!);
        var existing = currencies.FirstOrDefault(c => c.Code == code);
        var currency = existing ?? await (await Client.PostJsonAsync("/api/hotel/currencies", new
        {
            code,
            name = code,
            symbol = code,
            decimalPlaces = (byte)2,
            isBaseCurrency = false,
            isActive = true,
        })).ReadAsAsync<CurrencyDto>();

        // A second currency with the same code is refused.
        await AssertBadRequest(
            await Client.PostJsonAsync("/api/hotel/currencies", new
            {
                code = currency.Code,
                name = "Duplicate",
                symbol = "x",
                decimalPlaces = (byte)2,
                isBaseCurrency = false,
                isActive = true,
            }),
            "already exists");

        // Editing name/symbol keeps the code.
        var renamed = await (await Client.PutJsonAsync($"/api/hotel/currencies/{currency.Id}", new
        {
            code = currency.Code,
            name = ApiTestFixture.Unique("CR Cur"),
            symbol = "$$",
            decimalPlaces = (byte)2,
            isBaseCurrency = false,
            isActive = true,
        })).ReadAsAsync<CurrencyDto>();
        Assert.Equal(currency.Code, renamed.Code);
        Assert.NotEqual(currency.Name, renamed.Name);

        // The base currency exists (setup seeds it; create when an older
        // database predates the seeding).
        currencies = await Client.GetJsonAsync<List<CurrencyDto>>("/api/hotel/currencies?activeOnly=false");
        var baseCurrency = currencies.FirstOrDefault(c => c.IsBaseCurrency);
        if (baseCurrency is null)
        {
            baseCurrency = await (await Client.PostJsonAsync("/api/hotel/currencies", new
            {
                code = "NPR",
                name = "Nepalese Rupee",
                symbol = "Rs",
                decimalPlaces = (byte)2,
                isBaseCurrency = true,
                isActive = true,
            })).ReadAsAsync<CurrencyDto>();
        }

        // Guards: the base currency never gets a rate; bad numbers refuse.
        var far = DateOnly.FromDateTime(DateTime.Today.AddYears(3)); // never applies to a real stay
        await AssertBadRequest(
            await Client.PostJsonAsync("/api/hotel/exchange-rates", new
            {
                currencyId = baseCurrency.Id,
                rateDate = far.ToString("yyyy-MM-dd"),
                publishedRate = 1m,
                marginPercent = 0m,
                rateSource = "Manual",
            }),
            "base currency");
        await AssertBadRequest(
            await Client.PostJsonAsync("/api/hotel/exchange-rates", new
            {
                currencyId = currency.Id,
                rateDate = far.ToString("yyyy-MM-dd"),
                publishedRate = 0m,
                marginPercent = 0m,
                rateSource = "Manual",
            }),
            "greater than zero");
        await AssertBadRequest(
            await Client.PostJsonAsync("/api/hotel/exchange-rates", new
            {
                currencyId = currency.Id,
                rateDate = far.ToString("yyyy-MM-dd"),
                publishedRate = 100m,
                marginPercent = 100m,
                rateSource = "Manual",
            }),
            "between 0 and 100");

        // Upsert: a rate for that far-future date; margin 0 → applied ==
        // published; a second POST for the SAME date updates in place (the
        // upsert key), it does not create a second row.
        var rate = await (await Client.PostJsonAsync("/api/hotel/exchange-rates", new
        {
            currencyId = currency.Id,
            rateDate = far.ToString("yyyy-MM-dd"),
            publishedRate = 77.5m,
            marginPercent = 0m,
            rateSource = "Manual",
        })).ReadAsAsync<ExchangeRateDto>();
        Assert.Equal(77.5m, rate.AppliedRate);
        Assert.Equal("Manual", rate.RateSource);

        var updatedRate = await (await Client.PostJsonAsync("/api/hotel/exchange-rates", new
        {
            currencyId = currency.Id,
            rateDate = far.ToString("yyyy-MM-dd"),
            publishedRate = 80.25m,
            marginPercent = 0m,
            rateSource = "NRB",
        })).ReadAsAsync<ExchangeRateDto>();
        Assert.Equal(rate.Id, updatedRate.Id);           // same row, updated
        Assert.Equal(80.25m, updatedRate.AppliedRate);

        // DELETE (wired in the 12/2 push, first test coverage here): the row
        // disappears and its date is free to enter again.
        var deleted = await Client.DeleteAsync($"/api/hotel/exchange-rates/{rate.Id}");
        Assert.Equal(HttpStatusCode.NoContent, deleted.StatusCode);
        var afterDelete = await Client.GetJsonAsync<List<ExchangeRateDto>>(
            $"/api/hotel/exchange-rates?currencyId={currency.Id}&from={far:yyyy-MM-dd}&to={far:yyyy-MM-dd}");
        Assert.DoesNotContain(afterDelete!, r => r.Id == rate.Id);

        var recreated = await (await Client.PostJsonAsync("/api/hotel/exchange-rates", new
        {
            currencyId = currency.Id,
            rateDate = far.ToString("yyyy-MM-dd"),
            publishedRate = 81m,
            marginPercent = 0m,
            rateSource = "Manual",
        })).ReadAsAsync<ExchangeRateDto>();
        Assert.NotEqual(rate.Id, recreated.Id);          // the date was genuinely free

        // Leave the database as found: remove the row this test re-created.
        await Client.DeleteAsync($"/api/hotel/exchange-rates/{recreated.Id}");

        // Deleting an unknown id is a 404, not a 500.
        var missing = await Client.DeleteAsync($"/api/hotel/exchange-rates/{Guid.NewGuid()}");
        Assert.Equal(HttpStatusCode.NotFound, missing.StatusCode);
    }

    // ---- default switching: policies + rate plans -------------------------

    [Fact]
    public async Task Policy_and_rate_plan_defaults_switch_and_new_plans_round_trip()
    {
        // Policy A becomes default, then B takes the slot: exactly ONE
        // default survives every switch (ClearDefaultAsync clears the rest).
        var policyA = await (await Client.PostJsonAsync("/api/hotel/cancellation-policies", new
        {
            name = ApiTestFixture.Unique("CR Pol A"),
            freeCancelUnit = "Days",
            freeCancelValue = 1,
            lateChargeType = "None",
            lateChargeValue = (decimal?)null,
            noShowChargeType = "None",
            noShowChargeValue = (decimal?)null,
            isDefault = true,
            isActive = true,
        })).ReadAsAsync<CancellationPolicyDto>();
        Assert.True(policyA.IsDefault);

        var policyB = await (await Client.PostJsonAsync("/api/hotel/cancellation-policies", new
        {
            name = ApiTestFixture.Unique("CR Pol B"),
            freeCancelUnit = "Days",
            freeCancelValue = 0,
            lateChargeType = "None",
            lateChargeValue = (decimal?)null,
            noShowChargeType = "FixedAmount",
            noShowChargeValue = 500m,
            isDefault = true,
            isActive = true,
        })).ReadAsAsync<CancellationPolicyDto>();
        Assert.True(policyB.IsDefault);

        var policies = await Client.GetJsonAsync<List<CancellationPolicyDto>>("/api/hotel/cancellation-policies?activeOnly=false");
        Assert.True(policies!.Single(p => p.IsDefault).Id == policyB.Id, "the new default must clear the old one");

        await AssertBadRequest(
            await Client.PostJsonAsync("/api/hotel/cancellation-policies", new
            {
                name = policyB.Name,
                freeCancelUnit = "Days",
                freeCancelValue = 0,
                lateChargeType = "None",
                lateChargeValue = (decimal?)null,
                noShowChargeType = "None",
                noShowChargeValue = (decimal?)null,
                isDefault = false,
                isActive = true,
            }),
            "already exists");

        // Rate plans: a NEW plan can take the default slot (clearing the
        // seeded one) — and the shared default is RESTORED in finally, so
        // the booking-engine tests keep finding exactly one.
        var plans = await Client.GetJsonAsync<List<RatePlanDto>>("/api/hotel/rate-plans?activeOnly=false");
        var original = plans!.Single(p => p.IsDefault);
        var guestCategory = (await Client.GetJsonAsync<List<GuestCategoryDto>>("/api/hotel/guest-categories?activeOnly=false"))!.First();
        var roomType = await CreateRoomTypeAsync("CR Plan Type");

        RatePlanDto? created = null;
        try
        {
            created = await (await Client.PostJsonAsync("/api/hotel/rate-plans", new
            {
                name = ApiTestFixture.Unique("CR Plan"),
                mealPlan = "EP",
                guestCategoryId = original.GuestCategoryId,
                validFrom = (DateOnly?)null,
                validTo = (DateOnly?)null,
                applicableDaysMask = 127,
                cancellationPolicyId = policyB.Id,
                companyName = (string?)null,
                priority = 60,
                taxInclusive = false,
                isDefault = true,
                isActive = true,
                rates = new[] { new { roomTypeId = roomType.Id, nightlyRate = 2500m } },
            })).ReadAsAsync<RatePlanDto>();
            Assert.True(created.IsDefault);

            var afterSwitch = await Client.GetJsonAsync<List<RatePlanDto>>("/api/hotel/rate-plans?activeOnly=false");
            Assert.True(afterSwitch!.Single(p => p.IsDefault).Id == created.Id,
                "the new plan must have cleared the seeded default");

            // A second plan with the same name is refused, and the rate grid
            // round-trips.
            await AssertBadRequest(
                await Client.PostJsonAsync("/api/hotel/rate-plans", new
                {
                    name = created.Name,
                    mealPlan = "CP",
                    guestCategoryId = original.GuestCategoryId,
                    applicableDaysMask = 127,
                    isDefault = false,
                    isActive = true,
                    rates = new[] { new { roomTypeId = roomType.Id, nightlyRate = 3000m } },
                }),
                "already exists");

            var fetched = await Client.GetJsonAsync<RatePlanDto>($"/api/hotel/rate-plans/{created.Id}");
            Assert.Equal(2500m, fetched!.Rates.Single().NightlyRate);
        }
        finally
        {
            // Put the seeded plan back in the default slot (this clears the
            // test plan's default) and deactivate the test plan.
            var restore = await Client.PutJsonAsync($"/api/hotel/rate-plans/{original.Id}", new
            {
                name = original.Name,
                mealPlan = original.MealPlan,
                guestCategoryId = original.GuestCategoryId,
                validFrom = original.ValidFrom,
                validTo = original.ValidTo,
                applicableDaysMask = original.ApplicableDaysMask,
                cancellationPolicyId = original.CancellationPolicyId,
                companyName = original.CompanyName,
                priority = original.Priority,
                taxInclusive = original.TaxInclusive,
                isDefault = true,
                isActive = original.IsActive,
                rates = original.Rates.Select(r => new { roomTypeId = r.RoomTypeId, nightlyRate = r.NightlyRate }).ToList(),
            });
            Assert.Equal(HttpStatusCode.OK, restore.StatusCode);

            if (created is not null)
            {
                var deactivate = await Client.PatchJsonAsync($"/api/hotel/rate-plans/{created.Id}/active", new { isActive = false });
                Assert.Equal(HttpStatusCode.OK, deactivate.StatusCode);
            }

            var final = await Client.GetJsonAsync<List<RatePlanDto>>("/api/hotel/rate-plans?activeOnly=false");
            Assert.Equal(original.Id, final!.Single(p => p.IsDefault).Id);
        }
    }

    /// <summary>A three-letter code starting with Z that no existing currency
    /// uses (letters only — the service rejects anything else).</summary>
    private static string FreeCurrencyCode(List<CurrencyDto> existing)
    {
        var taken = existing.Select(c => c.Code).ToHashSet(StringComparer.OrdinalIgnoreCase);
        for (var attempt = 0; attempt < 50; attempt++)
        {
            var candidate = "Z" + Guid.NewGuid().ToString("N")[..2].ToUpperInvariant();
            // Hex can contain digits — map any digit to a letter.
            candidate = new string(candidate.Select(ch => char.IsLetter(ch) ? ch : (char)('A' + (ch - '0'))).ToArray());
            if (!taken.Contains(candidate)) return candidate;
        }
        throw new InvalidOperationException("Could not find a free currency code.");
    }

    private sealed record GenResponse(int RoomsCreated);
}
