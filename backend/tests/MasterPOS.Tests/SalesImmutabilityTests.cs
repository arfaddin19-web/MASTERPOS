using MasterPOS.Application.Inventory;
using MasterPOS.Application.Masters;
using MasterPOS.Application.Sales;
using MasterPOS.Infrastructure.Persistence;
using MasterPOS.Tests.Testing;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace MasterPOS.Tests;

/// <summary>
/// The database-level half of "a closed sales bill and every posted credit
/// note are permanent": SQL Server triggers (Sales.trg_Orders_*,
/// Sales.trg_SalesReturns_Immutable, Sales.trg_SalesReturnLines_Immutable) that
/// roll back any UPDATE/DELETE of a Paid/Cancelled order, its lines or
/// payments, or of any posted return — no matter who issues it (the API, SSMS,
/// an ad-hoc script). These tests fire raw SQL directly at those tables to
/// prove the locks hold outside the application, and exercise the legitimate
/// append-only writes (journal link, return stamp, cheque deposit, audit
/// stamps) that must keep working through the API.
/// </summary>
[Collection(ApiCollection.Name)]
public class SalesImmutabilityTests(ApiTestFixture fixture)
{
    private HttpClient Client => fixture.AdminClient;

    private async Task<(ProductDto Rice, WarehouseDto Warehouse)> SeedSellableRiceAsync()
    {
        var unit = await MastersTestHelpers.CreateUnitAsync(Client, "Kg");
        var warehouse = await MastersTestHelpers.CreateWarehouseAsync(Client, fixture.BranchId, "Immutability Store");
        var rice = await MastersTestHelpers.CreateProductAsync(Client, unit.Id, "Rice", productType: "Inventory",
            defaultWarehouseId: warehouse.Id, salePrice: 100, isVatApplicable: true);
        await Client.PostJsonAsync("/api/inventory/opening-stock",
            new CreateOpeningStockRequest(warehouse.Id, DateOnly.FromDateTime(DateTime.UtcNow), null, null,
                [new CreateOpeningStockLineRequest(rice.Id, 50, 60)]));
        return (rice, warehouse);
    }

    /// <summary>Opens a Takeaway bill with one Rs.100 VAT-applicable Rice line
    /// and closes it (cash payment then close). Returns the closed DTO and the
    /// bill's line + payment ids read straight from the database.</summary>
    private async Task<(OrderDto Closed, Guid LineId, Guid PaymentId)> CloseRiceBillAsync()
    {
        var (rice, _) = await SeedSellableRiceAsync();
        var order = await (await Client.PostJsonAsync("/api/sales/orders",
            new CreateOrderRequest("Takeaway", null, null, null))).ReadAsAsync<OrderDto>();
        await Client.PostJsonAsync($"/api/sales/orders/{order.Id}/lines", new AddOrderLineRequest(rice.Id, 1, null));
        var current = await Client.GetJsonAsync<OrderDto>($"/api/sales/orders/{order.Id}");
        await Client.PostJsonAsync($"/api/sales/orders/{order.Id}/payments",
            new AddPaymentRequest(current!.GrandTotalAmount, "Cash", null, null, null, null));
        var closed = await (await Client.PostJsonAsync($"/api/sales/orders/{order.Id}/close-bill",
            new CloseBillRequest("Vat"))).ReadAsAsync<OrderDto>();

        using var scope = fixture.Factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<MasterPosDbContext>();
        var lineId = await db.OrderLines.Where(l => l.OrderId == order.Id).Select(l => l.Id).SingleAsync();
        var paymentId = await db.OrderPayments.Where(p => p.OrderId == order.Id).Select(p => p.Id).SingleAsync();
        return (closed, lineId, paymentId);
    }

    private Task<string> ConnectionStringAsync()
    {
        using var scope = fixture.Factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<MasterPosDbContext>();
        return Task.FromResult(db.Database.GetDbConnection().ConnectionString);
    }

    /// <summary>Runs a raw DML statement and asserts the sales-immutability
    /// triggers rolled it back (SqlException whose message contains
    /// <paramref name="messageContains"/>). A fresh connection per attempt —
    /// the trigger's ROLLBACK aborts the batch, so a poisoned connection could
    /// mask a real success.</summary>
    private static async Task AssertTamperRejectedAsync(string sql, string connectionString,
        (string Name, object Value)[] parameters, string messageContains)
    {
        var ex = await Assert.ThrowsAnyAsync<Exception>(async () =>
        {
            await using var conn = new SqlConnection(connectionString);
            await conn.OpenAsync();
            await using var cmd = conn.CreateCommand();
            cmd.CommandText = sql;
            foreach (var (name, value) in parameters)
                cmd.Parameters.AddWithValue(name, value);
            await cmd.ExecuteNonQueryAsync();
        });
        var sqlEx = Assert.IsType<SqlException>(ex);
        Assert.Contains(messageContains, sqlEx.Message, StringComparison.OrdinalIgnoreCase);
    }

    private async Task<decimal> ReadOrderTotalAsync(Guid orderId)
    {
        using var scope = fixture.Factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<MasterPosDbContext>();
        return await db.Orders.Where(o => o.Id == orderId).Select(o => o.GrandTotalAmount).SingleAsync();
    }

    [Fact]
    public async Task A_paid_bill_its_lines_and_its_payments_are_immutable_against_raw_SQL()
    {
        var (closed, lineId, paymentId) = await CloseRiceBillAsync();
        Assert.Equal(OrderDtoStatusPaid, closed.Status);
        var conn = await ConnectionStringAsync();
        var orderId = closed.Id;

        // Rewriting any history column, un-closing, or deleting the bill.
        await AssertTamperRejectedAsync("UPDATE Sales.Orders SET GrandTotalAmount = 999 WHERE Id = @id", conn,
            [("@id", orderId)], "cannot be modified");
        await AssertTamperRejectedAsync("UPDATE Sales.Orders SET Status = N'Open' WHERE Id = @id", conn,
            [("@id", orderId)], "cannot be modified");
        await AssertTamperRejectedAsync("UPDATE Sales.Orders SET OrderNumber = N'HACKED' WHERE Id = @id", conn,
            [("@id", orderId)], "cannot be modified");
        await AssertTamperRejectedAsync("UPDATE Sales.Orders SET IsDeleted = 1 WHERE Id = @id", conn,
            [("@id", orderId)], "cannot be modified");
        await AssertTamperRejectedAsync("DELETE FROM Sales.Orders WHERE Id = @id", conn,
            [("@id", orderId)], "cannot be deleted");

        // Rewriting or deleting a line item of the closed bill.
        await AssertTamperRejectedAsync("UPDATE Sales.OrderLines SET Quantity = 99 WHERE Id = @id", conn,
            [("@id", lineId)], "cannot be modified");
        await AssertTamperRejectedAsync("UPDATE Sales.OrderLines SET LineTotalAmount = 999 WHERE Id = @id", conn,
            [("@id", lineId)], "cannot be modified");
        await AssertTamperRejectedAsync("DELETE FROM Sales.OrderLines WHERE Id = @id", conn,
            [("@id", lineId)], "cannot be modified or deleted");

        // Rewriting or deleting a recorded payment of the closed bill.
        await AssertTamperRejectedAsync("UPDATE Sales.OrderPayments SET Amount = 999 WHERE Id = @id", conn,
            [("@id", paymentId)], "cannot be modified or deleted");
        await AssertTamperRejectedAsync("UPDATE Sales.OrderPayments SET PaymentMode = N'Card' WHERE Id = @id", conn,
            [("@id", paymentId)], "cannot be modified or deleted");
        await AssertTamperRejectedAsync("DELETE FROM Sales.OrderPayments WHERE Id = @id", conn,
            [("@id", paymentId)], "cannot be deleted");

        // POS prices are VAT-inclusive (see OrderService:961-987); a Rs 100 item
        // costs Rs 100. VAT is the extracted portion, never stacked on top.
        Assert.Equal(100m, await ReadOrderTotalAsync(orderId));
    }

    [Fact]
    public async Task The_append_only_links_and_audit_stamps_stay_writable_on_a_closed_bill()
    {
        var (closed, _, _) = await CloseRiceBillAsync();
        var conn = await ConnectionStringAsync();
        var orderId = closed.Id;

        // The whitelist lets the app keep stamping the auto-posted journal
        // entry and the return marker, plus the audit timestamps.
        AssertTamperSucceeds(
            "UPDATE Sales.Orders SET JournalEntryId = JournalEntryId, ReturnedAtUtc = ReturnedAtUtc WHERE Id = @id",
            conn, [("@id", orderId)]);
        AssertTamperSucceeds(
            "UPDATE Sales.Orders SET ModifiedAtUtc = SYSUTCDATETIME(), ModifiedByUserId = NULL WHERE Id = @id",
            conn, [("@id", orderId)]);

        // Everything outside the whitelist is still history.
        await AssertTamperRejectedAsync("UPDATE Sales.Orders SET GrandTotalAmount = 113.01 WHERE Id = @id", conn,
            [("@id", orderId)], "cannot be modified");
    }

    [Fact]
    public async Task A_posted_credit_note_and_its_lines_are_immutable_and_the_return_stamp_still_applies()
    {
        var (closed, lineId, _) = await CloseRiceBillAsync();

        // Posting the return through the app must still succeed — this is the
        // legitimate INSERT + the Orders.ReturnedAtUtc append-only write.
        var ret = await (await Client.PostJsonAsync("/api/sales/returns", new CreateSalesReturnRequest(
            closed.Id, "Immutability test return",
            [new SalesReturnLineRequest(lineId, 1)]))).ReadAsAsync<SalesReturnDto>();
        Assert.NotNull(ret.CreditNoteNumber);
        Assert.Single(ret.Lines);

        using (var scope = fixture.Factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<MasterPosDbContext>();
            var stamped = await db.Orders.Where(o => o.Id == closed.Id).Select(o => o.ReturnedAtUtc).SingleAsync();
            Assert.NotNull(stamped);
        }

        var conn = await ConnectionStringAsync();
        await AssertTamperRejectedAsync("UPDATE Sales.SalesReturns SET Reason = N'hacked' WHERE Id = @id", conn,
            [("@id", ret.Id)], "can never be modified or deleted");
        await AssertTamperRejectedAsync("UPDATE Sales.SalesReturns SET GrandTotalAmount = 999 WHERE Id = @id", conn,
            [("@id", ret.Id)], "can never be modified or deleted");
        await AssertTamperRejectedAsync("DELETE FROM Sales.SalesReturns WHERE Id = @id", conn,
            [("@id", ret.Id)], "can never be modified or deleted");

        var retLineId = ret.Lines.Single().Id;
        await AssertTamperRejectedAsync("UPDATE Sales.SalesReturnLines SET Quantity = 99 WHERE Id = @id", conn,
            [("@id", retLineId)], "can never be modified or deleted");
        await AssertTamperRejectedAsync("DELETE FROM Sales.SalesReturnLines WHERE Id = @id", conn,
            [("@id", retLineId)], "can never be modified or deleted");
    }

    [Fact]
    public async Task Depositing_a_closed_bills_cheque_still_works_after_the_bill_is_locked()
    {
        var unit = await MastersTestHelpers.CreateUnitAsync(Client, "Pcs");
        var delivery = await MastersTestHelpers.CreateProductAsync(Client, unit.Id, "Cheque Delivery",
            productType: "Service", salePrice: 100, isVatApplicable: false);

        var order = await (await Client.PostJsonAsync("/api/sales/orders",
            new CreateOrderRequest("Takeaway", null, null, null))).ReadAsAsync<OrderDto>();
        await Client.PostJsonAsync($"/api/sales/orders/{order.Id}/lines", new AddOrderLineRequest(delivery.Id, 1, null));
        var current = await Client.GetJsonAsync<OrderDto>($"/api/sales/orders/{order.Id}");
        var paid = await (await Client.PostJsonAsync($"/api/sales/orders/{order.Id}/payments",
            new AddPaymentRequest(current!.GrandTotalAmount, "Cheque", null, "Nepal Bank", "E2E-CHQ-001", DateOnly.FromDateTime(DateTime.UtcNow)))).ReadAsAsync<OrderDto>();
        Assert.Equal("PartiallyPaid", paid.Status);

        await Client.PostJsonAsync($"/api/sales/orders/{order.Id}/close-bill", new CloseBillRequest("Vat"));

        using (var scope = fixture.Factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<MasterPosDbContext>();
            var paymentId = await db.OrderPayments.Where(p => p.OrderId == order.Id).Select(p => p.Id).SingleAsync();

            // The deposit stamps DepositedAtUtc on a payment that now belongs to
            // a Paid bill — the exact whitelisted write the trigger must allow.
            (await Client.PostJsonAsync($"/api/accounting/cheques/{paymentId}/deposit?source=Order", new { }))
                .EnsureSuccessStatusCode();

            var deposited = await db.OrderPayments
                .Where(p => p.Id == paymentId).Select(p => p.DepositedAtUtc).SingleAsync();
            Assert.NotNull(deposited);
        }
    }

    [Fact]
    public async Task Open_orders_stay_fully_editable_via_raw_SQL()
    {
        var (rice, _) = await SeedSellableRiceAsync();
        var order = await (await Client.PostJsonAsync("/api/sales/orders",
            new CreateOrderRequest("Takeaway", null, null, null))).ReadAsAsync<OrderDto>();
        var lined = await (await Client.PostJsonAsync($"/api/sales/orders/{order.Id}/lines",
            new AddOrderLineRequest(rice.Id, 1, null))).ReadAsAsync<OrderDto>();
        var lineId = lined.Lines!.Single().Id;

        var conn = await ConnectionStringAsync();
        AssertTamperSucceeds("UPDATE Sales.Orders SET Note = N'still editable' WHERE Id = @id", conn,
            [("@id", order.Id)]);
        AssertTamperSucceeds("UPDATE Sales.OrderLines SET Quantity = 2 WHERE Id = @id", conn,
            [("@id", lineId)]);
        AssertTamperSucceeds("DELETE FROM Sales.OrderLines WHERE Id = @id", conn, [("@id", lineId)]);
    }

    private static void AssertTamperSucceeds(string sql, string connectionString,
        (string Name, object Value)[] parameters)
    {
        using var conn = new SqlConnection(connectionString);
        conn.Open();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = sql;
        foreach (var (name, value) in parameters)
            cmd.Parameters.AddWithValue(name, value);
        cmd.ExecuteNonQuery();
    }

    private const string OrderDtoStatusPaid = "Paid";
}