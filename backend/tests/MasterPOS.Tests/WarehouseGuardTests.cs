using System.Net;
using MasterPOS.Application.Inventory;
using MasterPOS.Application.Masters;
using MasterPOS.Tests.Testing;

namespace MasterPOS.Tests;

/// <summary>
/// Warehouse freeze rule (owner decision): once any product has transacted
/// under a warehouse — a StockLedger row keys warehouse + product together —
/// the warehouse accepts NO edit (rename/default toggle) and NO delete, so
/// stock history keeps pointing at something operators and reports recognise.
/// Before the first transaction it stays freely editable and deletable, and
/// the stock itself is never touched by either attempt.
/// </summary>
[Collection(ApiCollection.Name)]
public class WarehouseGuardTests(ApiTestFixture fixture)
{
    private HttpClient Client => fixture.AdminClient;

    [Fact]
    public async Task Warehouse_freezes_edit_and_delete_after_first_stock_transaction_but_stays_free_before_it()
    {
        var fresh = await MastersTestHelpers.CreateWarehouseAsync(Client, fixture.BranchId, "Guard Fresh");
        var stocked = await MastersTestHelpers.CreateWarehouseAsync(Client, fixture.BranchId, "Guard Stocked");

        // BEFORE any transaction: both operations are free.
        var renameFresh = await Client.PutJsonAsync($"/api/masters/warehouses/{fresh.Id}",
            new UpdateWarehouseRequest("Guard Fresh Renamed", false));
        Assert.Equal(HttpStatusCode.OK, renameFresh.StatusCode);
        Assert.Equal("Guard Fresh Renamed", (await renameFresh.ReadAsAsync<WarehouseDto>()).Name);

        var deleteFresh = await Client.DeleteAsync($"/api/masters/warehouses/{fresh.Id}");
        Assert.Equal(HttpStatusCode.NoContent, deleteFresh.StatusCode);

        // Give 'stocked' its first real stock transaction via Opening Stock.
        var unit = await MastersTestHelpers.CreateUnitAsync(Client);
        var product = await MastersTestHelpers.CreateProductAsync(Client, unit.Id, "Guard Item");
        var opening = await Client.PostJsonAsync("/api/inventory/opening-stock", new CreateOpeningStockRequest(
            stocked.Id, DateOnly.FromDateTime(DateTime.UtcNow), null, null,
            [new CreateOpeningStockLineRequest(product.Id, 10, 100)]));
        Assert.Equal(HttpStatusCode.OK, opening.StatusCode);

        // AFTER the transaction: no edit — the rename attempt is rejected and
        // the original name survives.
        var renameStocked = await Client.PutJsonAsync($"/api/masters/warehouses/{stocked.Id}",
            new UpdateWarehouseRequest("Guard Stocked Renamed", false));
        Assert.Equal(HttpStatusCode.BadRequest, renameStocked.StatusCode);
        Assert.Contains("stock transactions", await renameStocked.Content.ReadAsStringAsync(), StringComparison.OrdinalIgnoreCase);

        // ...and no delete.
        var deleteStocked = await Client.DeleteAsync($"/api/masters/warehouses/{stocked.Id}");
        Assert.Equal(HttpStatusCode.BadRequest, deleteStocked.StatusCode);
        Assert.Contains("in use", await deleteStocked.Content.ReadAsStringAsync(), StringComparison.OrdinalIgnoreCase);

        // The frozen warehouse is untouched and its stock intact. (The helper
        // unique-suffixes the created name — assert against the returned DTO's
        // real name so "the blocked rename changed nothing" is exact.)
        var list = await Client.GetJsonAsync<List<WarehouseDto>>("/api/masters/warehouses");
        Assert.Contains(list, w => w.Id == stocked.Id && w.Name == stocked.Name);
        Assert.DoesNotContain(list, w => w.Id == fresh.Id);

        var ledger = await Client.GetJsonAsync<List<StockLedgerEntryDto>>(
            $"/api/inventory/reports/ledger?productId={product.Id}&warehouseId={stocked.Id}");
        Assert.True(ledger!.Any(e => e.QuantityIn > 0), "the warehouse's stock must survive the blocked edit and delete");
    }
}
