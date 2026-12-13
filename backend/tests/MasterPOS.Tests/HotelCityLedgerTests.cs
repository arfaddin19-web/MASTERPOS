using System.Net;
using MasterPOS.Application.Hotel;
using MasterPOS.Application.Masters;
using MasterPOS.Tests.Testing;

namespace MasterPOS.Tests;

/// <summary>
/// City ledger (section-3 slice 3) — the corporate-account side of
/// "Credit to company": a Company-mode guest-bill payment must name the party
/// it charges, the ledger sums charged/received/outstanding per party, and
/// receipts pay the account down (never exceeding what is owed).
///
/// Assertions are scoped to a UNIQUE party this test creates, so the shared
/// fixture database's other data cannot move the numbers.
/// </summary>
[Collection(ApiCollection.Name)]
public class HotelCityLedgerTests(ApiTestFixture fixture)
{
    private HttpClient Client => fixture.AdminClient;

    [Fact]
    public async Task Company_payments_charge_a_party_and_receipts_pay_it_down()
    {
        var party = await MastersTestHelpers.CreatePartyAsync(Client, "Customer", ApiTestFixture.Unique("Ledger Co"));

        // An open folio with 1000 owed.
        var roomType = await (await Client.PostJsonAsync("/api/hotel/room-types", new
        {
            name = ApiTestFixture.Unique("Ledger Type"),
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
            roomNumber = ApiTestFixture.Unique("LG"),
            roomTypeId = roomType.Id,
            isSmoking = false,
            isActive = true,
        })).ReadAsAsync<RoomDto>();
        var guest = await (await Client.PostJsonAsync("/api/hotel/guests", new
        {
            guestName = ApiTestFixture.Unique("Ledger Guest"),
            phone = "9800000101",
            isVip = false,
            isDoNotRent = false,
            loyaltyPoints = 0,
            isActive = true,
        })).ReadAsAsync<GuestDto>();
        var stay = await (await Client.PostJsonAsync("/api/hotel/front-desk/check-in", new
        {
            roomId = room.Id,
            guestId = guest.Id,
            expectedCheckOut = DateOnly.FromDateTime(DateTime.Today.AddDays(1)).ToString("yyyy-MM-dd"),
            nightlyRate = 0m,
        })).ReadAsAsync<RoomStayDto>();
        var folio = await Client.GetJsonAsync<FolioDto>($"/api/hotel/folios/stay/{stay.Id}");
        var posted = await Client.PostJsonAsync($"/api/hotel/folios/{folio!.Id}/charges",
            new { chargeType = "Restaurant", description = "Banquet dinner", quantity = 1, unitPrice = 1000m });
        Assert.Equal(HttpStatusCode.OK, posted.StatusCode);

        // A Company tender with no company named is refused.
        var noParty = await Client.PostJsonAsync($"/api/hotel/folios/{folio.Id}/payments",
            new { paymentMode = "Company", amount = 1000m });
        Assert.Equal(HttpStatusCode.BadRequest, noParty.StatusCode);
        Assert.Contains("Choose the company", await noParty.Content.ReadAsStringAsync(), StringComparison.OrdinalIgnoreCase);

        // With the party it lands and shows on the ledger.
        var pay = await Client.PostJsonAsync($"/api/hotel/folios/{folio.Id}/payments",
            new { paymentMode = "Company", amount = 1000m, companyPartyId = party.Id });
        Assert.Equal(HttpStatusCode.OK, pay.StatusCode);

        var ledger = await Client.GetJsonAsync<List<CityLedgerRowDto>>("/api/hotel/city-ledger");
        var row = ledger.Single(r => r.PartyId == party.Id);
        Assert.Equal(1000m, row.Charged);
        Assert.Equal(0m, row.Received);
        Assert.Equal(1000m, row.Outstanding);

        // A receipt cannot exceed the outstanding balance…
        var over = await Client.PostJsonAsync($"/api/hotel/city-ledger/{party.Id}/receipts",
            new { amount = 1500m, paymentMode = "Cash" });
        Assert.Equal(HttpStatusCode.BadRequest, over.StatusCode);
        Assert.Contains("exceeds the outstanding", await over.Content.ReadAsStringAsync(), StringComparison.OrdinalIgnoreCase);

        // …nor be taken in Company mode (it would cancel itself out).
        var companyMode = await Client.PostJsonAsync($"/api/hotel/city-ledger/{party.Id}/receipts",
            new { amount = 100m, paymentMode = "Company" });
        Assert.Equal(HttpStatusCode.BadRequest, companyMode.StatusCode);
        Assert.Contains("Company mode", await companyMode.Content.ReadAsStringAsync(), StringComparison.OrdinalIgnoreCase);

        // A valid receipt pays the account down.
        var receipt = await (await Client.PostJsonAsync($"/api/hotel/city-ledger/{party.Id}/receipts",
            new { amount = 400m, paymentMode = "Bank", reference = "TRF-001" })).ReadAsAsync<CityLedgerRowDto>();
        Assert.Equal(400m, receipt.Received);
        Assert.Equal(600m, receipt.Outstanding);

        // The party's entries show both sides, newest first.
        var entries = await Client.GetJsonAsync<List<CityLedgerEntryDto>>($"/api/hotel/city-ledger/{party.Id}/entries");
        Assert.Equal(2, entries.Count);
        Assert.Equal("Received", entries[0].Kind);
        Assert.Equal(400m, entries[0].Amount);
        Assert.Equal("Charged", entries[1].Kind);
        Assert.Equal(1000m, entries[1].Amount);
        Assert.NotNull(entries[1].RoomNumber);
    }
}
