using MasterPOS.Application.Accounting;
using MasterPOS.Application.Inventory;
using MasterPOS.Application.Purchase;
using MasterPOS.Application.Reports;
using MasterPOS.Application.Sales;
using MasterPOS.Infrastructure.Persistence;
using MasterPOS.Tests.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace MasterPOS.Tests;

/// <summary>FIFO stock valuation (decision 11/27/2026): the value behind
/// Stock in Hand, tracked as receipt layers and burned oldest-first.
///
/// The invariant every case below is really about:
/// <c>ΔStock in Hand (journal) == ΔΣ layers</c> — the ledger and the layers
/// must move by the same rupee for every movement, because the ledger is
/// what the accounts read and the layers are what the stock reports read.
/// Each test captures its own before/after deltas rather than absolute
/// figures, since the suite shares one database.</summary>
[Collection(ApiCollection.Name)]
public class FifoStockValueTests(ApiTestFixture fixture)
{
    private HttpClient Client => fixture.AdminClient;

    private async Task<decimal> StockInHandAsync()
    {
        using var scope = fixture.Factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<MasterPosDbContext>();
        var accountId = await db.ChartOfAccounts
            .Where(a => a.Name == "Stock in Hand" && !a.IsDeleted)
            .Select(a => a.Id)
            .FirstOrDefaultAsync();
        if (accountId == Guid.Empty) return 0m;
        return await db.JournalEntryLines
                .Where(l => l.AccountId == accountId)
                .SumAsync(l => (decimal?)(l.DebitAmount - l.CreditAmount)) ?? 0m;
    }

    private async Task<decimal> LayerValueAsync(Guid productId)
    {
        using var scope = fixture.Factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<MasterPosDbContext>();
        return await db.StockValueLayers
                .Where(l => l.ProductId == productId && l.QuantityRemaining > 0m)
                .SumAsync(l => (decimal?)(l.QuantityRemaining * l.UnitCost)) ?? 0m;
    }

    private async Task<List<(decimal Remaining, decimal UnitCost)>> LayersAsync(Guid productId)
    {
        using var scope = fixture.Factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<MasterPosDbContext>();
        var rows = await db.StockValueLayers
            .Where(l => l.ProductId == productId && l.QuantityRemaining > 0m)
            .OrderBy(l => l.CreatedAtUtc).ThenBy(l => l.Id)
            .Select(l => new { l.QuantityRemaining, l.UnitCost })
            .ToListAsync();
        return rows.Select(r => (r.QuantityRemaining, r.UnitCost)).ToList();
    }

    private async Task<decimal> CogsOfAsync(Guid orderId)
    {
        using var scope = fixture.Factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<MasterPosDbContext>();
        var journalId = await db.Orders.Where(o => o.Id == orderId).Select(o => o.JournalEntryId).SingleAsync();
        var cogsAccountId = await db.ChartOfAccounts
            .Where(a => a.Name == "Cost of Goods Sold" && !a.IsDeleted)
            .Select(a => a.Id)
            .FirstOrDefaultAsync();
        if (cogsAccountId == Guid.Empty) return 0m;
        return await db.JournalEntryLines
                .Where(l => l.JournalEntryId == journalId && l.AccountId == cogsAccountId)
                .SumAsync(l => (decimal?)l.DebitAmount) ?? 0m;
    }

    private async Task<Guid> PurchaseAsync(Guid unitId, Guid warehouseId, Guid productId, decimal qty, decimal rate)
    {
        var supplier = await MastersTestHelpers.CreatePartyAsync(Client, "Supplier", "FIFO Supplier");
        var invoice = await (await Client.PostJsonAsync("/api/purchase/invoices", new CreatePurchaseInvoiceRequest(
            supplier.Id, null, DateOnly.FromDateTime(DateTime.UtcNow), null, null))).ReadAsAsync<PurchaseInvoiceDto>();
        await Client.PostJsonAsync($"/api/purchase/invoices/{invoice.Id}/lines",
            new AddPurchaseInvoiceLineRequest(productId, unitId, qty, rate, 0, 0));
        await Client.PostJsonAsync($"/api/purchase/invoices/{invoice.Id}/post", new { });
        return invoice.Id;
    }

    private async Task<Guid> SellAsync(Guid productId, decimal qty)
    {
        var order = await (await Client.PostJsonAsync("/api/sales/orders",
            new CreateOrderRequest("Takeaway", null, null, null))).ReadAsAsync<OrderDto>();
        await Client.PostJsonAsync($"/api/sales/orders/{order.Id}/lines", new AddOrderLineRequest(productId, qty, null));
        var current = await Client.GetJsonAsync<OrderDto>($"/api/sales/orders/{order.Id}");
        await Client.PostJsonAsync($"/api/sales/orders/{order.Id}/payments",
            new AddPaymentRequest(current!.GrandTotalAmount, "Cash", null, null, null, null));
        await Client.PostJsonAsync($"/api/sales/orders/{order.Id}/close-bill", new { billType = "Pan" });
        return order.Id;
    }

    [Fact]
    public async Task Sales_burn_the_oldest_receipt_first_and_the_ledger_keeps_matching_the_layers()
    {
        var unit = await MastersTestHelpers.CreateUnitAsync(Client, "Kg");
        var warehouse = await MastersTestHelpers.CreateWarehouseAsync(Client, fixture.BranchId, "FIFO Store");
        var product = await MastersTestHelpers.CreateProductAsync(
            Client, unit.Id, "FIFO Item", defaultWarehouseId: warehouse.Id, purchasePrice: 100m, salePrice: 400m);

        var stockBefore = await StockInHandAsync();
        var layersBefore = await LayerValueAsync(product.Id);

        // Two receipts at different costs: 10 @ Rs.200 then 10 @ Rs.250.
        await PurchaseAsync(unit.Id, warehouse.Id, product.Id, 10, 200);
        await PurchaseAsync(unit.Id, warehouse.Id, product.Id, 10, 250);

        var afterReceipts = await LayersAsync(product.Id);
        Assert.Equal(2, afterReceipts.Count);
        Assert.Equal(200m, afterReceipts[0].UnitCost);
        Assert.Equal(250m, afterReceipts[1].UnitCost);

        // The ledger gained exactly the receipts' value, and so did Σ layers.
        Assert.Equal(4500m, (await StockInHandAsync()) - stockBefore);
        Assert.Equal(4500m, (await LayerValueAsync(product.Id)) - layersBefore);

        // Selling 12 burns 10 @ 200 (the oldest) + 2 @ 250 — FIFO, not the
        // current price and not the average.
        var orderId = await SellAsync(product.Id, 12);
        Assert.Equal(2500m, await CogsOfAsync(orderId));

        var left = await LayersAsync(product.Id);
        Assert.Single(left);
        Assert.Equal(8m, left[0].Remaining);
        Assert.Equal(250m, left[0].UnitCost);

        // THE invariant: the ledger and the layers moved by the same rupee.
        var stockAfter = await StockInHandAsync();
        var layersAfter = await LayerValueAsync(product.Id);
        Assert.Equal(4500m - 2500m, stockAfter - stockBefore);
        Assert.Equal(stockAfter - stockBefore, layersAfter - layersBefore);
    }

    [Fact]
    public async Task Stock_that_predates_the_layers_is_valued_by_the_purchase_price_fallback()
    {
        var unit = await MastersTestHelpers.CreateUnitAsync(Client, "Pc");
        var warehouse = await MastersTestHelpers.CreateWarehouseAsync(Client, fixture.BranchId, "Fallback Store");
        var product = await MastersTestHelpers.CreateProductAsync(
            Client, unit.Id, "Fallback Item", defaultWarehouseId: warehouse.Id, purchasePrice: 120m, salePrice: 300m);

        // An opening-stock voucher brings QUANTITY but never any value (it is
        // the perpetual-cutover button that books value), so this product has
        // units and zero layers — exactly the gap the fallback exists for.
        await Client.PostJsonAsync("/api/inventory/opening-stock", new CreateOpeningStockRequest(
            warehouse.Id, DateOnly.FromDateTime(DateTime.UtcNow), null, null,
            [new CreateOpeningStockLineRequest(product.Id, 5, 60)]));
        Assert.Equal(0m, await LayerValueAsync(product.Id));

        var stockBefore = await StockInHandAsync();
        var orderId = await SellAsync(product.Id, 3);

        // 3 × Rs.120 (PurchasePrice) — never Rs.0, never negative. The credit
        // shows as a DROP in Stock in Hand (it is a sale), and the layers stay
        // untouched: this is stock that was never valued in, which is exactly
        // the gap the fallback exists to cover.
        Assert.Equal(360m, await CogsOfAsync(orderId));
        Assert.Equal(-360m, (await StockInHandAsync()) - stockBefore);
        Assert.Equal(0m, await LayerValueAsync(product.Id));
    }

    [Fact]
    public async Task A_shrinkage_count_burns_the_oldest_layers_and_prices_it_that_way()
    {
        var unit = await MastersTestHelpers.CreateUnitAsync(Client, "Box");
        var warehouse = await MastersTestHelpers.CreateWarehouseAsync(Client, fixture.BranchId, "Count Store");
        var product = await MastersTestHelpers.CreateProductAsync(
            Client, unit.Id, "Counted FIFO Item", defaultWarehouseId: warehouse.Id, purchasePrice: 90m, salePrice: 250m);

        await PurchaseAsync(unit.Id, warehouse.Id, product.Id, 10, 200);
        var stockBefore = await StockInHandAsync();

        // 10 on the books, 8 counted: two units of shrinkage, valued at the
        // oldest receipt (Rs.200), not at today's price (Rs.90).
        var adjustment = await (await Client.PostJsonAsync("/api/inventory/adjustments",
            new CreateStockAdjustmentRequest(
                warehouse.Id, DateOnly.FromDateTime(DateTime.UtcNow), null, "FIFO count",
                [new CreateStockAdjustmentLineRequest(product.Id, 8)]))).ReadAsAsync<StockAdjustmentDto>();

        using (var scope = fixture.Factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<MasterPosDbContext>();
            var journalId = await db.JournalEntries
                .Where(e => e.Narration != null && e.Narration.Contains(adjustment.AdjustmentNumber))
                .Select(e => e.Id)
                .SingleAsync();
            var stockAccountId = await db.ChartOfAccounts
                .Where(a => a.Name == "Stock in Hand" && !a.IsDeleted)
                .Select(a => a.Id)
                .SingleAsync();
            var credited = await db.JournalEntryLines
                .Where(l => l.JournalEntryId == journalId && l.AccountId == stockAccountId)
                .SumAsync(l => (decimal?)l.CreditAmount);
            Assert.Equal(400m, credited); // 2 × Rs.200
        }

        Assert.Equal(400m, stockBefore - (await StockInHandAsync()));
        Assert.Single(await LayersAsync(product.Id)); // 8 × Rs.200 left
    }

    [Fact]
    public async Task Stock_summary_and_stock_valuation_price_the_same_stock_identically()
    {
        var unit = await MastersTestHelpers.CreateUnitAsync(Client, "Kg");
        var warehouse = await MastersTestHelpers.CreateWarehouseAsync(Client, fixture.BranchId, "Agree Store");
        var product = await MastersTestHelpers.CreateProductAsync(
            Client, unit.Id, "Agreement Item", defaultWarehouseId: warehouse.Id, purchasePrice: 100m, salePrice: 250m);

        // Receipt at Rs.200 while the product's own price says Rs.100 — if the
        // two reports disagreed, this is exactly where they would split.
        await PurchaseAsync(unit.Id, warehouse.Id, product.Id, 10, 200);

        var summary = await Client.GetJsonAsync<List<StockSummaryRowDto>>(
            "/api/inventory/reports/stock-summary?fromDate=2000-01-01&toDate=2099-12-31");
        var summaryRow = Assert.Single(summary!, r => r.ProductId == product.Id);

        var valuation = await Client.GetJsonAsync<StockValuationDto>("/api/reports/stock-valuation");
        var valuationRow = Assert.Single(valuation!.Rows, r => r.ProductId == product.Id);

        // Same stock, same money: value and rate agree to the paisa.
        Assert.Equal(valuationRow.Value, summaryRow.Amount);
        Assert.Equal(valuationRow.UnitCost, summaryRow.Rate);
        Assert.Equal(2000m, summaryRow.Amount);   // 10 × Rs.200 receipt cost
        Assert.Equal(200m, summaryRow.Rate);
        Assert.Equal(valuation.TotalValue, valuation.Rows.Sum(r => r.Value));
    }

    [Fact]
    public async Task Stock_summary_item_filter_returns_only_the_picked_product()
    {
        var unit = await MastersTestHelpers.CreateUnitAsync(Client, "Kg");
        var warehouse = await MastersTestHelpers.CreateWarehouseAsync(Client, fixture.BranchId, "Filter Store");
        var picked = await MastersTestHelpers.CreateProductAsync(
            Client, unit.Id, "Picked Item", defaultWarehouseId: warehouse.Id, purchasePrice: 100m, salePrice: 250m);
        var other = await MastersTestHelpers.CreateProductAsync(
            Client, unit.Id, "Other Item", defaultWarehouseId: warehouse.Id, purchasePrice: 100m, salePrice: 250m);

        await PurchaseAsync(unit.Id, warehouse.Id, picked.Id, 10, 200);
        await PurchaseAsync(unit.Id, warehouse.Id, other.Id, 7, 150);

        // The Item filter in the report's filter panel used to be ignored — the
        // picker narrowed nothing and every item still came back.
        var filtered = await Client.GetJsonAsync<List<StockSummaryRowDto>>(
            $"/api/inventory/reports/stock-summary?fromDate=2000-01-01&toDate=2099-12-31&productId={picked.Id}");
        var row = Assert.Single(filtered!);
        Assert.Equal(picked.Id, row.ProductId);
        Assert.Equal(10m, row.Balance);

        // Without the filter both items are still there.
        var all = await Client.GetJsonAsync<List<StockSummaryRowDto>>(
            "/api/inventory/reports/stock-summary?fromDate=2000-01-01&toDate=2099-12-31");
        Assert.Equal(2, all!.Count(r => r.ProductId == picked.Id || r.ProductId == other.Id));
    }
}
