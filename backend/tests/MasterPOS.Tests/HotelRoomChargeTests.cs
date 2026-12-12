using System.Net;
using MasterPOS.Application.Hotel;
using MasterPOS.Application.Sales;
using MasterPOS.Tests.Testing;

namespace MasterPOS.Tests;

/// <summary>
/// POS bill â†’ guest folio ("Charge to room") â€” the integration that makes a
/// hotel's restaurant/room-service revenue land on the guest's bill instead of
/// vanishing at the counter. A competitor table-stakes feature (Aegis: "integrate
/// directly with guest folios for hassle-free checkout"; Sarvanam: room-service
/// integration) and the one gap our own module map called the biggest
/// credibility hole.
///
/// Pinned here, end to end against the real host: the payment records
/// <c>PaymentMode.RoomCharge</c>, the matching <c>FolioCharge</c> carries
/// <c>SourceOrderId</c>, the bill still closes to Paid with no cash taken, the
/// mode refuses to work without an in-house stay, and removing the payment
/// corrects the guest's bill with a linked REVERSAL (never a delete — and never
/// against a settled bill, which is closed history).
/// </summary>
[Collection(ApiCollection.Name)]
public class HotelRoomChargeTests(ApiTestFixture fixture)
{
    private HttpClient Client => fixture.AdminClient;

    /// <summary>Own room type + room + guest, checked in â€” a walk-in stay the
    /// test fully controls, so nothing here depends on another test's data.</summary>
    private async Task<RoomStayDto> CheckInGuestAsync()
    {
        var roomType = await (await Client.PostJsonAsync("/api/hotel/room-types", new
        {
            name = ApiTestFixture.Unique("Deluxe"),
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
            roomNumber = ApiTestFixture.Unique("RM"),
            roomTypeId = roomType.Id,
            isSmoking = false,
            isActive = true,
        })).ReadAsAsync<RoomDto>();

        var guest = await (await Client.PostJsonAsync("/api/hotel/guests", new
        {
            guestName = ApiTestFixture.Unique("Room Charge Guest"),
            phone = "9800000000",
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

        Assert.Equal("InHouse", stay.Status);
        return stay;
    }

    /// <summary>An open one-line bill (a Service product, so no stock story
    /// distracts from the money path) plus its total.</summary>
    private async Task<(OrderDto Order, decimal Total)> OpenBillAsync()
    {
        var unit = await MastersTestHelpers.CreateUnitAsync(Client);
        var product = await MastersTestHelpers.CreateProductAsync(Client, unit.Id, "Room Service", productType: "Service");

        var order = await (await Client.PostJsonAsync("/api/sales/orders",
            new CreateOrderRequest("Takeaway", null, null, null))).ReadAsAsync<OrderDto>();
        await Client.PostJsonAsync($"/api/sales/orders/{order.Id}/lines",
            new AddOrderLineRequest(product.Id, 1, null));

        var current = await Client.GetJsonAsync<OrderDto>($"/api/sales/orders/{order.Id}");
        Assert.NotNull(current);
        Assert.True(current!.GrandTotalAmount > 0);
        return (current, current.GrandTotalAmount);
    }

    [Fact]
    public async Task A_room_charge_payment_lands_on_the_guests_folio_and_the_bill_still_closes()
    {
        var stay = await CheckInGuestAsync();
        var (order, total) = await OpenBillAsync();

        // No cash changes hands â€” the whole amount goes to the room.
        var payment = await Client.PostJsonAsync($"/api/sales/orders/{order.Id}/payments",
            new AddPaymentRequest(total, "RoomCharge", null, null, null, null, RoomStayId: stay.Id));
        Assert.Equal(HttpStatusCode.OK, payment.StatusCode);

        var paid = await payment.ReadAsAsync<OrderDto>();
        Assert.Equal(total, paid.AmountPaid);
        Assert.Equal(0m, paid.AmountRemaining);
        Assert.Equal("RoomCharge", Assert.Single(paid.Payments!).PaymentMode);

        // The folio now carries exactly one charge for this order.
        var folio = await Client.GetJsonAsync<FolioDto>($"/api/hotel/folios/stay/{stay.Id}");
        Assert.NotNull(folio);
        var charge = Assert.Single(folio!.Charges.Where(c => c.SourceOrderId == order.Id));
        Assert.Equal(total, charge.Amount);
        Assert.Equal("Restaurant", charge.ChargeType);
        Assert.Equal(1m, charge.Quantity);

        // â€¦and the bill closes to Paid with no cash tendered: the room charge
        // IS the payment that satisfies the close guard.
        var closed = await (await Client.PostJsonAsync($"/api/sales/orders/{order.Id}/close-bill",
            new { billType = "Vat" })).ReadAsAsync<OrderDto>();
        Assert.Equal("Paid", closed.Status);
        Assert.False(string.IsNullOrWhiteSpace(closed.BillNo));

        // A closed bill's folio charge is still there â€” the guest owes it.
        var folioAfterClose = await Client.GetJsonAsync<FolioDto>($"/api/hotel/folios/stay/{stay.Id}");
        Assert.Single(folioAfterClose!.Charges.Where(c => c.SourceOrderId == order.Id));
    }

    [Fact]
    public async Task Removing_the_room_charge_payment_reverses_its_folio_charge_with_a_linked_row()
    {
        var stay = await CheckInGuestAsync();
        var (order, total) = await OpenBillAsync();

        var payment = await Client.PostJsonAsync($"/api/sales/orders/{order.Id}/payments",
            new AddPaymentRequest(total, "RoomCharge", null, null, null, null, RoomStayId: stay.Id));
        var paid = await payment.ReadAsAsync<OrderDto>();
        var paymentId = Assert.Single(paid.Payments!).Id;

        var folio = await Client.GetJsonAsync<FolioDto>($"/api/hotel/folios/stay/{stay.Id}");
        Assert.Single(folio!.Charges.Where(c => c.SourceOrderId == order.Id));

        var remove = await Client.DeleteAsync($"/api/sales/orders/{order.Id}/payments/{paymentId}");
        Assert.Equal(HttpStatusCode.OK, remove.StatusCode);

        // The guest's bill is corrected by a linked REVERSAL, never a delete:
        // the original charge stays for history and a negative row nets it to
        // zero — the guest is no longer billed for money the POS no longer
        // recognises, and the audit trail keeps both sides.
        var folioAfter = await Client.GetJsonAsync<FolioDto>($"/api/hotel/folios/stay/{stay.Id}");
        var related = folioAfter!.Charges.Where(c => c.SourceOrderId == order.Id).ToList();
        Assert.Equal(2, related.Count);
        var original = related.Single(c => c.Amount > 0);
        var reversal = related.Single(c => c.Amount < 0);
        Assert.Equal(original.Id, reversal.SourceChargeId);
        Assert.Equal(-original.Amount, reversal.Amount);
        Assert.Equal(0m, related.Sum(c => c.Amount));

        var reloaded = await Client.GetJsonAsync<OrderDto>($"/api/sales/orders/{order.Id}");
        Assert.Equal(0m, reloaded!.AmountPaid);
        Assert.Equal("Open", reloaded.Status);
    }

    [Fact]
    public async Task Removing_a_room_charge_after_the_bill_has_settled_is_refused()
    {
        var stay = await CheckInGuestAsync();
        var (order, total) = await OpenBillAsync();

        var payment = await Client.PostJsonAsync($"/api/sales/orders/{order.Id}/payments",
            new AddPaymentRequest(total, "RoomCharge", null, null, null, null, RoomStayId: stay.Id));
        var paid = await payment.ReadAsAsync<OrderDto>();
        var paymentId = Assert.Single(paid.Payments!).Id;

        // Settle the guest's bill in full (pay it off, then settle).
        var folio = await Client.GetJsonAsync<FolioDto>($"/api/hotel/folios/stay/{stay.Id}");
        Assert.NotNull(folio);
        var pay = await Client.PostJsonAsync($"/api/hotel/folios/{folio!.Id}/payments",
            new { paymentMode = "Cash", amount = total });
        Assert.Equal(HttpStatusCode.OK, pay.StatusCode);
        var settle = await Client.PostJsonAsync($"/api/hotel/folios/{folio.Id}/settle",
            new { paymentMode = "Cash", amount = 0m });
        Assert.Equal(HttpStatusCode.OK, settle.StatusCode);

        // The bill is closed history now — the counter can no longer take its
        // charge back; the removal is refused with a clear message instead of
        // silently editing a settled folio.
        var remove = await Client.DeleteAsync($"/api/sales/orders/{order.Id}/payments/{paymentId}");
        Assert.Equal(HttpStatusCode.BadRequest, remove.StatusCode);
        Assert.Contains("settled", await remove.Content.ReadAsStringAsync(), StringComparison.OrdinalIgnoreCase);

        // Nothing changed: the charge is still on the settled bill.
        var folioAfter = await Client.GetJsonAsync<FolioDto>($"/api/hotel/folios/stay/{stay.Id}");
        Assert.Equal("Settled", folioAfter!.Status);
        Assert.Equal(total, folioAfter.Charges.Where(c => c.SourceOrderId == order.Id).Sum(c => c.Amount));
    }

    [Fact]
    public async Task Direct_check_out_refuses_while_the_bill_still_has_a_balance()
    {
        var stay = await CheckInGuestAsync();
        var folio = await Client.GetJsonAsync<FolioDto>($"/api/hotel/folios/stay/{stay.Id}");
        Assert.NotNull(folio);

        // One manual charge so the guest owes money.
        var post = await Client.PostJsonAsync($"/api/hotel/folios/{folio!.Id}/charges",
            new { chargeType = "Service", description = "Minibar", quantity = 1, unitPrice = 500m });
        Assert.Equal(HttpStatusCode.OK, post.StatusCode);

        // The list's direct Check out must NOT strand the balance on an open bill.
        var checkout = await Client.PostJsonAsync($"/api/hotel/front-desk/stays/{stay.Id}/check-out", new { });
        Assert.Equal(HttpStatusCode.BadRequest, checkout.StatusCode);
        Assert.Contains("balance", await checkout.Content.ReadAsStringAsync(), StringComparison.OrdinalIgnoreCase);

        // Pay the bill off, and the same check-out succeeds (guard blocks only
        // money actually owed; the settle path is unaffected).
        var pay = await Client.PostJsonAsync($"/api/hotel/folios/{folio.Id}/payments",
            new { paymentMode = "Cash", amount = 500m });
        Assert.Equal(HttpStatusCode.OK, pay.StatusCode);
        var retry = await Client.PostJsonAsync($"/api/hotel/front-desk/stays/{stay.Id}/check-out", new { });
        Assert.Equal(HttpStatusCode.OK, retry.StatusCode);
    }

    [Fact]
    public async Task A_room_charge_without_an_inhouse_stay_is_refused_before_any_money_is_recorded()
    {
        var (order, total) = await OpenBillAsync();

        var noStay = await Client.PostJsonAsync($"/api/sales/orders/{order.Id}/payments",
            new AddPaymentRequest(total, "RoomCharge", null, null, null, null));
        Assert.Equal(HttpStatusCode.BadRequest, noStay.StatusCode);
        Assert.Contains("in-house stay", await noStay.Content.ReadAsStringAsync(), StringComparison.OrdinalIgnoreCase);

        // Nothing was written: the order is still untouched.
        var reloaded = await Client.GetJsonAsync<OrderDto>($"/api/sales/orders/{order.Id}");
        Assert.Equal(0m, reloaded!.AmountPaid);
        Assert.Equal("Open", reloaded.Status);
        Assert.Empty(reloaded.Payments ?? Array.Empty<OrderPaymentDto>());

        // A stay that isn't in-house can't take one either: check out first.
        var stay = await CheckInGuestAsync();
        var checkout = await Client.PostJsonAsync($"/api/hotel/front-desk/stays/{stay.Id}/check-out", new { });
        Assert.Equal(HttpStatusCode.OK, checkout.StatusCode);

        var (second, secondTotal) = await OpenBillAsync();
        var afterCheckout = await Client.PostJsonAsync($"/api/sales/orders/{second.Id}/payments",
            new AddPaymentRequest(secondTotal, "RoomCharge", null, null, null, null, RoomStayId: stay.Id));
        Assert.Equal(HttpStatusCode.BadRequest, afterCheckout.StatusCode);
        Assert.Contains("checked out", await afterCheckout.Content.ReadAsStringAsync(), StringComparison.OrdinalIgnoreCase);
    }
}
