using MasterPOS.Api.Sales;
using MasterPOS.Application.Common;
using MasterPOS.Application.Masters;
using MasterPOS.Application.Sales;
using MasterPOS.Domain.Common;
using MasterPOS.Domain.Sales;
using MasterPOS.Infrastructure.Persistence;
using MasterPOS.Tests.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;

namespace MasterPOS.Tests;

/// <summary>
/// The stale-draft sweep (StaleOpenOrderCleanupService -> OrderService.CancelStaleDraftsAsync):
/// the background job that keeps the POS "Open orders" list free of abandoned drafts so
/// operators never have to bulk-cancel by hand again.
///
/// The pins that matter:
///   * an abandoned draft (no money, nothing served) IS cancelled, with the reason and a
///     field-level AuditTrail row attributed to nobody (UserId null -- background shape);
///   * PartiallyPaid is never even a candidate (money recorded = human-only);
///   * OnHold WITH payments and orders whose items the kitchen released are SKIPPED and
///     counted, exactly like a hand cancel would refuse them;
///   * a fresh draft is untouched;
///   * the table is vacated on cancel, but never while another live order still sits on it
///     (the batch edge the single-order CancelAsync cannot hit);
///   * the hosted service itself is registered (the wiring a future edit would most
///     plausibly silently undo).
///
/// Race note: orders are backdated 6 days and swept with a 5-day cutoff. The test host's
/// OWN background sweep (Orders:StaleOpenDays = 7) can never treat a 6-day-old draft as
/// stale, so only this test's direct call can cancel these orders -- no timing flakiness
/// from the hosted service firing mid-run.
/// </summary>
[Collection(ApiCollection.Name)]
public class StaleOrderCleanupTests(ApiTestFixture fixture)
{
    private HttpClient Client => fixture.AdminClient;

    private const int StaleDays = 6;
    private const int CutoffDays = 5;
    private const string SweepReason = "Stale draft - swept by test";

    private async Task<OrderDto> CreateOrderAsync(string orderType = "Takeaway", Guid? tableId = null)
        => await (await Client.PostJsonAsync("/api/sales/orders",
            new CreateOrderRequest(orderType, tableId, tableId == null ? null : 2, null))).ReadAsAsync<OrderDto>();

    private async Task BackdateAsync(Guid orderId, int daysAgo)
    {
        using var scope = fixture.Factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<MasterPosDbContext>();
        var order = await db.Orders.SingleAsync(o => o.Id == orderId);
        order.OpenedAtUtc = DateTime.UtcNow.AddDays(-daysAgo);
        await db.SaveChangesAsync();
    }

    private async Task<StaleDraftSweepResult> SweepAsync(int cutoffDays = CutoffDays, string reason = SweepReason)
    {
        using var scope = fixture.Factory.Services.CreateScope();
        var orders = scope.ServiceProvider.GetRequiredService<IOrderService>();
        return await orders.CancelStaleDraftsAsync(DateTime.UtcNow.AddDays(-cutoffDays), reason);
    }

    private async Task<Order> GetEntityAsync(Guid orderId)
    {
        using var scope = fixture.Factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<MasterPosDbContext>();
        return await db.Orders.AsNoTracking().SingleAsync(o => o.Id == orderId);
    }

    /// <summary>Arranges the money states the API cannot reach without an open POS
    /// session: a payment row plus the status the app would have moved to.</summary>
    private async Task SetPaymentAndStatusAsync(Guid orderId, OrderStatus status)
    {
        using var scope = fixture.Factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<MasterPosDbContext>();
        var order = await db.Orders.SingleAsync(o => o.Id == orderId);
        db.OrderPayments.Add(new OrderPayment
        {
            OrderId = orderId,
            CompanyId = fixture.CompanyId,
            Amount = 10m,
            PaymentMode = PaymentMode.Cash,
            CashierUserId = fixture.AdminUserId,
            PaidAtUtc = DateTime.UtcNow,
        });
        order.Status = status;
        await db.SaveChangesAsync();
    }

    [Fact]
    public async Task Stale_open_draft_is_cancelled_with_reason_and_a_null_user_trail()
    {
        var order = await CreateOrderAsync();
        await BackdateAsync(order.Id, StaleDays);

        var result = await SweepAsync();

        Assert.Contains(order.OrderNumber, result.CancelledOrderNumbers);
        var entity = await GetEntityAsync(order.Id);
        Assert.Equal(OrderStatus.Cancelled, entity.Status);
        Assert.Equal(SweepReason, entity.CancelReason);
        Assert.NotNull(entity.ClosedAtUtc);

        // Field-level trail: Status/CancelReason/ClosedAtUtc diff, attributed to the
        // order's own company with NO user -- the documented background shape.
        using var scope = fixture.Factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<MasterPosDbContext>();
        var trail = await db.AuditTrailEntries.SingleAsync(t =>
            t.EntityId == order.Id && t.PropertyChangesJson.Contains("CancelReason"));
        Assert.Null(trail.UserId);
        Assert.Equal(fixture.CompanyId, trail.CompanyId);
        Assert.Contains("\"Property\":\"Status\"", trail.PropertyChangesJson);
    }

    [Fact]
    public async Task Partially_paid_orders_are_never_even_candidates()
    {
        var order = await CreateOrderAsync();
        await SetPaymentAndStatusAsync(order.Id, OrderStatus.PartiallyPaid);
        await BackdateAsync(order.Id, StaleDays);

        var result = await SweepAsync();

        Assert.DoesNotContain(order.OrderNumber, result.CancelledOrderNumbers);
        var entity = await GetEntityAsync(order.Id);
        Assert.Equal(OrderStatus.PartiallyPaid, entity.Status);
        Assert.Null(entity.CancelReason);
    }

    [Fact]
    public async Task On_hold_order_with_recorded_payments_is_skipped_and_counted()
    {
        // Reachable in production: take a partial payment, then hold the bill.
        // The sweep must refuse it exactly like CancelAsync would (payments guard).
        var order = await CreateOrderAsync();
        await SetPaymentAndStatusAsync(order.Id, OrderStatus.OnHold);
        await BackdateAsync(order.Id, StaleDays);

        var result = await SweepAsync();

        Assert.DoesNotContain(order.OrderNumber, result.CancelledOrderNumbers);
        Assert.True(result.SkippedWithPayments >= 1,
            $"expected at least one payment-held skip, got {result.SkippedWithPayments}");
        var entity = await GetEntityAsync(order.Id);
        Assert.Equal(OrderStatus.OnHold, entity.Status);
        Assert.Null(entity.CancelReason);
    }

    [Fact]
    public async Task Order_with_kitchen_released_items_is_skipped_and_counted()
    {
        var unit = await MastersTestHelpers.CreateUnitAsync(Client);
        var product = await MastersTestHelpers.CreateProductAsync(Client, unit.Id,
            ApiTestFixture.Unique("Sweep Item"), productType: "Service", isVatApplicable: false);
        var order = await CreateOrderAsync();
        await Client.PostJsonAsync($"/api/sales/orders/{order.Id}/lines",
            new AddOrderLineRequest(product.Id, 1, null));

        // The kitchen released the item (Ready) -- food has left the pass, so the
        // sweep may not wipe it off the bill, same as a hand cancel would refuse.
        using (var scope = fixture.Factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<MasterPosDbContext>();
            var line = await db.OrderLines.SingleAsync(l => l.OrderId == order.Id);
            line.KotStatus = KotLineStatus.Ready;
            await db.SaveChangesAsync();
        }
        await BackdateAsync(order.Id, StaleDays);

        var result = await SweepAsync();

        Assert.DoesNotContain(order.OrderNumber, result.CancelledOrderNumbers);
        Assert.True(result.SkippedWithReleasedItems >= 1,
            $"expected at least one kitchen-released skip, got {result.SkippedWithReleasedItems}");
        var entity = await GetEntityAsync(order.Id);
        Assert.Equal(OrderStatus.Open, entity.Status);
        Assert.Null(entity.CancelReason);
    }

    [Fact]
    public async Task Fresh_draft_is_left_alone()
    {
        var order = await CreateOrderAsync(); // OpenedAtUtc = now, far inside the cutoff

        var result = await SweepAsync();

        Assert.DoesNotContain(order.OrderNumber, result.CancelledOrderNumbers);
        var entity = await GetEntityAsync(order.Id);
        Assert.Equal(OrderStatus.Open, entity.Status);
    }

    [Fact]
    public async Task Cancelling_a_dine_in_draft_vacates_its_table()
    {
        var table = await (await Client.PostJsonAsync("/api/masters/tables",
            new CreateDiningTableRequest(fixture.BranchId, ApiTestFixture.Unique("T"), "Ground Floor", 4))).ReadAsAsync<DiningTableDto>();
        var order = await CreateOrderAsync("DineIn", table.Id);
        var seated = await Client.GetJsonAsync<DiningTableDto>($"/api/masters/tables/{table.Id}");
        Assert.Equal("Occupied", seated!.Status);

        await BackdateAsync(order.Id, StaleDays);
        var result = await SweepAsync();

        Assert.Contains(order.OrderNumber, result.CancelledOrderNumbers);
        var entity = await GetEntityAsync(order.Id);
        Assert.Equal(OrderStatus.Cancelled, entity.Status);
        var vacated = await Client.GetJsonAsync<DiningTableDto>($"/api/masters/tables/{table.Id}");
        Assert.Equal("Vacant", vacated!.Status);
    }

    [Fact]
    public async Task Table_is_not_vacated_while_another_live_order_still_sits_on_it()
    {
        // The batch edge the single-order CancelAsync cannot hit: a stale draft whose
        // table has since been re-seated (transfer/split histories). The sweep must
        // never free a table out from under a live bill.
        var table = await (await Client.PostJsonAsync("/api/masters/tables",
            new CreateDiningTableRequest(fixture.BranchId, ApiTestFixture.Unique("T"), "Ground Floor", 4))).ReadAsAsync<DiningTableDto>();
        var stale = await CreateOrderAsync("DineIn", table.Id);
        var other = await CreateOrderAsync(); // fresh draft, later moved onto the same table
        using (var scope = fixture.Factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<MasterPosDbContext>();
            var otherEntity = await db.Orders.SingleAsync(o => o.Id == other.Id);
            otherEntity.TableId = table.Id;
            await db.SaveChangesAsync();
        }
        await BackdateAsync(stale.Id, StaleDays);

        var result = await SweepAsync();

        Assert.Contains(stale.OrderNumber, result.CancelledOrderNumbers);
        var stillSeated = await Client.GetJsonAsync<DiningTableDto>($"/api/masters/tables/{table.Id}");
        Assert.Equal("Occupied", stillSeated!.Status);
        var otherEntityCheck = await GetEntityAsync(other.Id);
        Assert.Equal(OrderStatus.Open, otherEntityCheck.Status);
    }

    [Fact]
    public async Task Sweep_requires_a_reason()
    {
        await Assert.ThrowsAsync<AppException>(() =>
            SweepAsync(reason: " "));
    }

    [Fact]
    public void Stale_cleanup_service_is_registered_as_a_hosted_service()
    {
        var hosted = fixture.Factory.Services.GetServices<IHostedService>();
        Assert.Contains(hosted, s => s is StaleOpenOrderCleanupService);
    }
}
