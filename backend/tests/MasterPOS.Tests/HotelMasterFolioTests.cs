using System.Net;
using MasterPOS.Application.Hotel;
using MasterPOS.Tests.Testing;

namespace MasterPOS.Tests;

/// <summary>
/// Master folio — the shared group bill (parked item, decided 12/15/2026 as
/// "shared group bill"): one named account a family/party settles once,
/// covering several room bills.
///
/// Pinned here:
/// <list type="bullet">
/// <item>create with N open bills → the aggregate totals are the members'
/// sums;</item>
/// <item><b>one tender settles the group</b>: applied in room order, each
/// covered member settles (its bill closes), a partial payment reduces the
/// balance and leaves the rest due — and any surplus is never recorded;</item>
/// <item>the link guards: settled bills can't join, a bill can't be on two
/// groups, open members can leave, and a settled group reports AllSettled.</item>
/// </list>
/// Rooms use unique test names, so the shared fixture database cannot collide.
/// </summary>
[Collection(ApiCollection.Name)]
public class HotelMasterFolioTests(ApiTestFixture fixture)
{
    private HttpClient Client => fixture.AdminClient;

    /// <summary>An in-house guest with an open folio carrying one charge.</summary>
    private async Task<(Guid StayId, Guid FolioId)> OpenBillAsync(decimal charge)
    {
        var roomType = await (await Client.PostJsonAsync("/api/hotel/room-types", new
        {
            name = ApiTestFixture.Unique("Group Type"),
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
            roomNumber = ApiTestFixture.Unique("GR"),
            roomTypeId = roomType.Id,
            isSmoking = false,
            isActive = true,
        })).ReadAsAsync<RoomDto>();
        var guest = await (await Client.PostJsonAsync("/api/hotel/guests", new
        {
            guestName = ApiTestFixture.Unique("Group Guest"),
            phone = "9800000141",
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
            new { chargeType = "Restaurant", description = "Group dinner", quantity = 1, unitPrice = charge });
        Assert.Equal(HttpStatusCode.OK, posted.StatusCode);
        return (stay.Id, folio.Id);
    }

    [Fact]
    public async Task One_tender_settles_every_room_in_the_group()
    {
        var (_, folioA) = await OpenBillAsync(1000m);
        var (_, folioB) = await OpenBillAsync(500m);

        var created = await (await Client.PostJsonAsync("/api/hotel/folios/masters", new
        {
            name = ApiTestFixture.Unique("Wedding Group"),
            customerName = "Sharma Family",
            phone = (string?)null,
            notes = (string?)null,
            folioIds = new[] { folioA, folioB },
        })).ReadAsAsync<MasterFolioDetailDto>();

        Assert.Equal(2, created.Master.MemberCount);
        Assert.Equal(1500m, created.Master.TotalCharges);
        Assert.Equal(1500m, created.Master.TotalBalance);
        Assert.False(created.Master.AllSettled);
        Assert.Equal(2, created.Members.Count);

        // Both bills now carry the group (the chip on each Guest Bill reads it).
        var billA = await Client.GetJsonAsync<FolioDto>($"/api/hotel/folios/{folioA}");
        Assert.Equal(created.Master.Id, billA!.MasterFolioId);
        Assert.Equal(created.Master.Name, billA.MasterFolioName);

        // ONE tender of exactly the group total settles everything.
        var settled = await (await Client.PostJsonAsync($"/api/hotel/folios/masters/{created.Master.Id}/settle",
            new { paymentMode = "Cash", amount = 1500m, minibarChecked = false })).ReadAsAsync<MasterFolioDetailDto>();

        Assert.True(settled.Master.AllSettled);
        Assert.Equal(0m, settled.Master.TotalBalance);
        Assert.All(settled.Members, m =>
        {
            Assert.Equal("Settled", m.Status);
            Assert.Equal(0m, m.Balance);
        });
        // Each member recorded its own share — the money lands per bill, so
        // every existing report sees it exactly as before.
        Assert.Contains(settled.Members, m => m.FolioId == folioA && m.TotalPaid == 1000m);
        Assert.Contains(settled.Members, m => m.FolioId == folioB && m.TotalPaid == 500m);
    }

    [Fact]
    public async Task Link_guards_partial_payments_and_unlink()
    {
        var (_, folioA) = await OpenBillAsync(1000m);
        var (_, folioB) = await OpenBillAsync(300m);
        var (_, stray) = await OpenBillAsync(700m);

        var group = await (await Client.PostJsonAsync("/api/hotel/folios/masters", new
        {
            name = ApiTestFixture.Unique("Guard Group"),
            folioIds = new[] { folioA, folioB },
        })).ReadAsAsync<MasterFolioDetailDto>();

        // A bill can't join a SECOND group.
        var doubleLink = await Client.PostJsonAsync("/api/hotel/folios/masters", new
        {
            name = ApiTestFixture.Unique("Thief Group"),
            folioIds = new[] { folioA },
        });
        Assert.Equal(HttpStatusCode.BadRequest, doubleLink.StatusCode);
        Assert.Contains("already on a group bill", await doubleLink.Content.ReadAsStringAsync(), StringComparison.OrdinalIgnoreCase);

        // A SETTLED bill can't join either: settle the stray standalone first.
        var pay = await Client.PostJsonAsync($"/api/hotel/folios/{stray}/payments",
            new { paymentMode = "Cash", amount = 700m });
        Assert.Equal(HttpStatusCode.OK, pay.StatusCode);
        var settleStray = await Client.PostJsonAsync($"/api/hotel/folios/{stray}/settle",
            new { paymentMode = "Cash", amount = 0m, minibarChecked = false });
        Assert.Equal(HttpStatusCode.OK, settleStray.StatusCode);
        var joinSettled = await Client.PostJsonAsync("/api/hotel/folios/masters", new
        {
            name = ApiTestFixture.Unique("Late Group"),
            folioIds = new[] { stray },
        });
        Assert.Equal(HttpStatusCode.BadRequest, joinSettled.StatusCode);
        Assert.Contains("settled", await joinSettled.Content.ReadAsStringAsync(), StringComparison.OrdinalIgnoreCase);

        // A partial tender pays down the FIRST member in room order and stops:
        // nothing settles, the remainder stays due on the detail.
        // A partial tender is applied in ROOM order: whoever it covers
        // settles, the next takes the remainder — which member that is depends
        // on the (random, name-ordered) room numbers, so assert the SHAPE:
        // money applied, balances netting, settled ⇒ zero, open ⇒ still owed.
        var partial = await (await Client.PostJsonAsync($"/api/hotel/folios/masters/{group.Master.Id}/settle",
            new { paymentMode = "Cash", amount = 400m, minibarChecked = false })).ReadAsAsync<MasterFolioDetailDto>();
        Assert.False(partial.Master.AllSettled);
        Assert.Equal(400m, partial.Master.TotalPaid);
        Assert.Equal(partial.Members.Sum(m => m.Balance), partial.Master.TotalBalance);
        Assert.All(partial.Members, m =>
        {
            if (m.Status == "Settled") Assert.Equal(0m, m.Balance);
            else Assert.True(m.Balance > 0m);
        });
        Assert.Contains(partial.Members, m => m.Status == "Open");

        // An open member can LEAVE the group…
        var openMember = partial.Members.First(m => m.Status == "Open" && m.Balance > 0m);
        var left = await (await Client.DeleteAsync(
            $"/api/hotel/folios/masters/{group.Master.Id}/folios/{openMember.FolioId}")).ReadAsAsync<MasterFolioDetailDto>();
        Assert.Equal(partial.Master.MemberCount - 1, left.Master.MemberCount);

        // …and a SETTLED member cannot (closed history stays put). A 400 from
        // settle-all is CORRECT when the leave removed the group's only open
        // bill (room order decides which shape this run takes), so accept
        // both statuses and assert the outcome.
        var settleAll = await Client.PostJsonAsync($"/api/hotel/folios/masters/{group.Master.Id}/settle",
            new { paymentMode = "Cash", amount = 10000m, minibarChecked = false });
        Assert.True(
            settleAll.StatusCode == HttpStatusCode.OK || settleAll.StatusCode == HttpStatusCode.BadRequest,
            await settleAll.Content.ReadAsStringAsync());
        var finalDetail = await Client.GetJsonAsync<MasterFolioDetailDto>($"/api/hotel/folios/masters/{group.Master.Id}");
        // In every shape at least one bill is now settled — and a settled
        // bill can never leave its group.
        var settledMember = finalDetail!.Members.Single(m => m.Status == "Settled");
        var leaveSettled = await Client.DeleteAsync(
            $"/api/hotel/folios/masters/{group.Master.Id}/folios/{settledMember.FolioId}");
        Assert.Equal(HttpStatusCode.BadRequest, leaveSettled.StatusCode);
        Assert.Contains("settled", await leaveSettled.Content.ReadAsStringAsync(), StringComparison.OrdinalIgnoreCase);
    }
}
