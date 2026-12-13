using MasterPOS.Application.Inventory;
using MasterPOS.Application.Masters;
using MasterPOS.Application.Sales;
using MasterPOS.Domain.Common;
using MasterPOS.Infrastructure.Persistence;
using MasterPOS.Tests.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace MasterPOS.Tests;

/// <summary>
/// A posted credit note must stamp its REAL id onto the stock-ledger rows it
/// creates, otherwise the Stock Ledger can never resolve the credit-note number.
///
/// Regression for the write-path bug: SalesReturnService read ret.Id at the
/// point where it built the ledger entries, but the entity was neither added to
/// the context nor saved yet, and Id is store-generated (NEWSEQUENTIALID, no CLR
/// initializer) -- so ret.Id was Guid.Empty and EVERY SalesReturn ledger row was
/// written with ReferenceId = Guid.Empty. All 32 historical rows were affected
/// and no report-side lookup could ever repair them, because there is nothing to
/// join back to.
///
/// The fix mints the id client-side, which keeps the two invariants that method
/// is built around: warehouses are validated before anything is written, and
/// everything commits in ONE SaveChanges. This test pins both halves -- the raw
/// row's ReferenceId, and the number the report actually renders.
/// </summary>
[Collection(ApiCollection.Name)]
public class SalesReturnLedgerTests(ApiTestFixture fixture)
{
    private HttpClient Client => fixture.AdminClient;

    [Fact]
    public async Task A_posted_return_links_its_ledger_rows_to_the_credit_note()
    {
        // -- seed a sellable, stocked product and close a cash bill on it --
        var unit = await MastersTestHelpers.CreateUnitAsync(Client, "Kg");
        var warehouse = await MastersTestHelpers.CreateWarehouseAsync(Client, fixture.BranchId, "Return Ledger Store");
        var product = await MastersTestHelpers.CreateProductAsync(Client, unit.Id, "Return Ledger Rice",
            productType: "Inventory", defaultWarehouseId: warehouse.Id, salePrice: 100, isVatApplicable: true);
        await Client.PostJsonAsync("/api/inventory/opening-stock",
            new CreateOpeningStockRequest(warehouse.Id, DateOnly.FromDateTime(DateTime.UtcNow), null, null,
                [new CreateOpeningStockLineRequest(product.Id, 50, 60)]));

        var order = await (await Client.PostJsonAsync("/api/sales/orders",
            new CreateOrderRequest("Takeaway", null, null, null))).ReadAsAsync<OrderDto>();
        await Client.PostJsonAsync($"/api/sales/orders/{order.Id}/lines",
            new AddOrderLineRequest(product.Id, 1, null));
        var current = await Client.GetJsonAsync<OrderDto>($"/api/sales/orders/{order.Id}");
        await Client.PostJsonAsync($"/api/sales/orders/{order.Id}/payments",
            new AddPaymentRequest(current!.GrandTotalAmount, "Cash", null, null, null, null));
        var closed = await (await Client.PostJsonAsync($"/api/sales/orders/{order.Id}/close-bill",
            new CloseBillRequest("Vat"))).ReadAsAsync<OrderDto>();

        Guid lineId;
        using (var scope = fixture.Factory.Services.CreateScope())
        {
            var seeded = scope.ServiceProvider.GetRequiredService<MasterPosDbContext>();
            lineId = await seeded.OrderLines.Where(l => l.OrderId == order.Id).Select(l => l.Id).SingleAsync();
        }

        // -- post the return --
        var ret = await (await Client.PostJsonAsync("/api/sales/returns", new CreateSalesReturnRequest(
            closed.Id, "Ledger linkage test return",
            [new SalesReturnLineRequest(lineId, 1)]))).ReadAsAsync<SalesReturnDto>();
        Assert.NotNull(ret.CreditNoteNumber);
        Assert.NotEqual(Guid.Empty, ret.Id);

        // -- 1) the raw ledger row must point at THAT credit note --
        using (var scope = fixture.Factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<MasterPosDbContext>();
            var raw = await db.StockLedgerEntries
                .Where(e => e.ReferenceType == StockReferenceType.SalesReturn && e.ReferenceId == ret.Id)
                .ToListAsync();
            Assert.NotEmpty(raw);
            Assert.DoesNotContain(raw, e => e.ReferenceId == Guid.Empty);
        }

        // -- 2) ...and therefore the report must render its number --
        var ledger = await Client.GetJsonAsync<List<StockLedgerEntryDto>>(
            $"/api/inventory/reports/ledger?productId={product.Id}&warehouseId={warehouse.Id}");
        var entry = Assert.Single(ledger!, e => e.ReferenceType == "SalesReturn" && e.ReferenceId == ret.Id);
        Assert.Equal(ret.CreditNoteNumber, entry.ReferenceNo);
    }
}
