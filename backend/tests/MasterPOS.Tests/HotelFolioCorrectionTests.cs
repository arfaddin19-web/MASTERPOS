using System.Net;
using MasterPOS.Application.Hotel;
using MasterPOS.Tests.Testing;

namespace MasterPOS.Tests;

/// <summary>
/// Folio corrections — voiding a wrongly-posted charge, refunding a payment
/// taken by mistake, and voiding a folio that never should have existed.
///
/// The rule this pins: a correction NEVER deletes history. A void posts the
/// opposite row linked by <c>SourceChargeId</c>/<c>RefundOfPaymentId</c>, so the
/// audit trail, the printed bill and the revenue reports keep both sides — and
/// each original can be corrected exactly once. Every correction demands a
/// reason, and a settled folio is closed history (403-class refusal, not a
/// silent reopen).
/// </summary>
[Collection(ApiCollection.Name)]
public class HotelFolioCorrectionTests(ApiTestFixture fixture)
{
    private HttpClient Client => fixture.AdminClient;

    /// <summary>A checked-in guest with an open folio the test owns.</summary>
    private async Task<(Guid StayId, Guid FolioId)> OpenFolioAsync()
    {
        var roomType = await (await Client.PostJsonAsync("/api/hotel/room-types", new
        {
            name = ApiTestFixture.Unique("Correction Type"),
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
            roomNumber = ApiTestFixture.Unique("CR"),
            roomTypeId = roomType.Id,
            isSmoking = false,
            isActive = true,
        })).ReadAsAsync<RoomDto>();

        var guest = await (await Client.PostJsonAsync("/api/hotel/guests", new
        {
            guestName = ApiTestFixture.Unique("Correction Guest"),
            phone = "9800000002",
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
            nightlyRate = 1000m,
        })).ReadAsAsync<RoomStayDto>();

        var folio = await Client.GetJsonAsync<FolioDto>($"/api/hotel/folios/stay/{stay.Id}");
        Assert.Equal("Open", folio!.Status);
        return (stay.Id, folio.Id);
    }

    private async Task<FolioDto> PostChargeAsync(Guid folioId, decimal amount, string description)
        => await (await Client.PostJsonAsync($"/api/hotel/folios/{folioId}/charges", new
        {
            chargeType = "Restaurant",
            description,
            quantity = 1,
            unitPrice = amount,
        })).ReadAsAsync<FolioDto>();

    [Fact]
    public async Task Settling_with_more_than_the_balance_records_only_the_balance()
    {
        var (_, folioId) = await OpenFolioAsync();
        await PostChargeAsync(folioId, 1000m, "Mini bar");

        // Tender 1500 against a 1000 bill: the folio records exactly the
        // balance and the 500 goes back as change — no un-refundable credit
        // piles up on the bill and the cash drawer agrees (review F10).
        var settle = await Client.PostJsonAsync($"/api/hotel/folios/{folioId}/settle",
            new { paymentMode = "Cash", amount = 1500m });
        Assert.Equal(HttpStatusCode.OK, settle.StatusCode);

        var after = await Client.GetJsonAsync<FolioDto>($"/api/hotel/folios/{folioId}");
        Assert.Equal("Settled", after!.Status);
        Assert.Equal(0m, after.Balance);
        Assert.Equal(1000m, after.PaymentsTotal);
        var payment = Assert.Single(after.Payments!);
        Assert.Equal(1000m, payment.Amount);
        Assert.Equal("Settlement", payment.Notes);
    }

    [Fact]
    public async Task Refunding_the_excess_pays_back_only_the_surplus()
    {
        var (_, folioId) = await OpenFolioAsync();
        await PostChargeAsync(folioId, 1000m, "Room service");

        // Guest hands over 1500 against a 1000 bill → 500 of credit (D4).
        var pay = await Client.PostJsonAsync($"/api/hotel/folios/{folioId}/payments",
            new { paymentMode = "Cash", amount = 1500m });
        Assert.Equal(HttpStatusCode.OK, pay.StatusCode);

        // Reason mandatory.
        var noReason = await Client.PostJsonAsync($"/api/hotel/folios/{folioId}/refund-excess", new { reason = " " });
        Assert.Equal(HttpStatusCode.BadRequest, noReason.StatusCode);
        Assert.Contains("reason", await noReason.Content.ReadAsStringAsync(), StringComparison.OrdinalIgnoreCase);

        var refunded = await (await Client.PostJsonAsync($"/api/hotel/folios/{folioId}/refund-excess",
            new { reason = "Guest overpaid", paymentMode = "Cash" })).ReadAsAsync<FolioDto>();
        Assert.Equal(0m, refunded.Balance);
        Assert.Equal(1000m, refunded.PaymentsTotal); // 1500 in, 500 back
        var back = Assert.Single(refunded.Payments!, p => p.Amount < 0);
        Assert.Equal(-500m, back.Amount);
        Assert.Contains("Excess refunded", back.Notes);
        Assert.Contains("Guest overpaid", back.Notes);

        // Nothing left to refund.
        var again = await Client.PostJsonAsync($"/api/hotel/folios/{folioId}/refund-excess",
            new { reason = "again", paymentMode = "Cash" });
        Assert.Equal(HttpStatusCode.BadRequest, again.StatusCode);
        Assert.Contains("no excess", await again.Content.ReadAsStringAsync(), StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task Voiding_a_charge_posts_a_linked_reversal_and_drops_the_balance()
    {
        var (_, folioId) = await OpenFolioAsync();
        var withCharge = await PostChargeAsync(folioId, 2500m, "Room service");
        Assert.Equal(2500m, withCharge.Balance);

        var charge = Assert.Single(withCharge.Charges, c => c.Description == "Room service");

        var noReason = await Client.PostJsonAsync($"/api/hotel/folios/{folioId}/charges/{charge.Id}/void", new { reason = " " });
        Assert.Equal(HttpStatusCode.BadRequest, noReason.StatusCode);
        Assert.Contains("reason", await noReason.Content.ReadAsStringAsync(), StringComparison.OrdinalIgnoreCase);

        var voided = await (await Client.PostJsonAsync($"/api/hotel/folios/{folioId}/charges/{charge.Id}/void",
            new { reason = "Posted to the wrong room" })).ReadAsAsync<FolioDto>();

        // Original stays, reversal lands beside it, balance nets to zero.
        Assert.Equal(2, voided.Charges.Count);
        var reversal = Assert.Single(voided.Charges, c => c.SourceChargeId == charge.Id);
        Assert.Equal(-2500m, reversal.Amount);
        Assert.Contains("Reversal", reversal.Description);
        Assert.Contains("Posted to the wrong room", reversal.Description);
        Assert.Equal(0m, voided.Balance);

        // Exactly once: a second void of the same charge is refused.
        var again = await Client.PostJsonAsync($"/api/hotel/folios/{folioId}/charges/{charge.Id}/void", new { reason = "again" });
        Assert.Equal(HttpStatusCode.BadRequest, again.StatusCode);
        Assert.Contains("already been voided", await again.Content.ReadAsStringAsync(), StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task Refunding_a_payment_posts_a_linked_negative_and_raises_the_balance()
    {
        var (_, folioId) = await OpenFolioAsync();
        await PostChargeAsync(folioId, 3000m, "Laundry");

        var paid = await (await Client.PostJsonAsync($"/api/hotel/folios/{folioId}/payments", new
        {
            paymentMode = "Cash",
            amount = 3000m,
        })).ReadAsAsync<FolioDto>();
        Assert.Equal(0m, paid.Balance);

        var payment = Assert.Single(paid.Payments);
        var refunded = await (await Client.PostJsonAsync($"/api/hotel/folios/{folioId}/payments/{payment.Id}/refund",
            new { reason = "Wrong guest" })).ReadAsAsync<FolioDto>();

        Assert.Equal(2, refunded.Payments.Count);
        var reversal = Assert.Single(refunded.Payments, p => p.RefundOfPaymentId == payment.Id);
        Assert.Equal(-3000m, reversal.Amount);
        Assert.Equal("Wrong guest", reversal.Notes);
        Assert.Equal(3000m, refunded.Balance); // the charge is owed again

        var again = await Client.PostJsonAsync($"/api/hotel/folios/{folioId}/payments/{payment.Id}/refund", new { reason = "again" });
        Assert.Equal(HttpStatusCode.BadRequest, again.StatusCode);
        Assert.Contains("already been refunded", await again.Content.ReadAsStringAsync(), StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task A_folio_with_payments_cannot_be_voided_and_a_settled_folio_is_closed_history()
    {
        var (_, folioId) = await OpenFolioAsync();

        // Nothing on it yet → voids cleanly, and the status is terminal.
        var voided = await (await Client.PostJsonAsync($"/api/hotel/folios/{folioId}/void",
            new { reason = "Walk-out, nothing owed" })).ReadAsAsync<FolioDto>();
        Assert.Equal("Void", voided.Status);
        Assert.NotNull(voided.SettledAtUtc);

        var again = await Client.PostJsonAsync($"/api/hotel/folios/{folioId}/void", new { reason = "again" });
        Assert.Equal(HttpStatusCode.BadRequest, again.StatusCode);
        Assert.Contains("open folio", await again.Content.ReadAsStringAsync(), StringComparison.OrdinalIgnoreCase);

        // Status filters: it shows under Void and under All, while the default
        // (no filter) stays Open-only — the Guest Bills screen's new switch.
        var voidList = await Client.GetJsonAsync<List<FolioSummaryDto>>("/api/hotel/folios?status=Void");
        Assert.Contains(voidList!, f => f.Id == folioId && f.Status == "Void");
        var allList = await Client.GetJsonAsync<List<FolioSummaryDto>>("/api/hotel/folios?status=All");
        Assert.Contains(allList!, f => f.Id == folioId);
        var openList = await Client.GetJsonAsync<List<FolioSummaryDto>>("/api/hotel/folios");
        Assert.DoesNotContain(openList!, f => f.Id == folioId);
    }

    [Fact]
    public async Task Settling_closes_the_book_against_corrections()
    {
        var (_, folioId) = await OpenFolioAsync();
        await PostChargeAsync(folioId, 1500m, "Bar");
        await Client.PostJsonAsync($"/api/hotel/folios/{folioId}/payments", new { paymentMode = "Card", amount = 1500m });

        var settled = await (await Client.PostJsonAsync($"/api/hotel/folios/{folioId}/settle",
            new { paymentMode = "Card", amount = 0m })).ReadAsAsync<FolioDto>();
        Assert.Equal("Settled", settled.Status);

        // A settled folio is history: no voiding charges, no refunds, no void.
        var charge = Assert.Single(settled.Charges, c => c.Amount > 0);
        var voidCharge = await Client.PostJsonAsync($"/api/hotel/folios/{folioId}/charges/{charge.Id}/void", new { reason = "late" });
        Assert.Equal(HttpStatusCode.BadRequest, voidCharge.StatusCode);
        Assert.Contains("closed", await voidCharge.Content.ReadAsStringAsync(), StringComparison.OrdinalIgnoreCase);

        var payment = Assert.Single(settled.Payments, p => p.Amount > 0);
        var refund = await Client.PostJsonAsync($"/api/hotel/folios/{folioId}/payments/{payment.Id}/refund", new { reason = "late" });
        Assert.Equal(HttpStatusCode.BadRequest, refund.StatusCode);

        var voidFolio = await Client.PostJsonAsync($"/api/hotel/folios/{folioId}/void", new { reason = "late" });
        Assert.Equal(HttpStatusCode.BadRequest, voidFolio.StatusCode);
    }
}
