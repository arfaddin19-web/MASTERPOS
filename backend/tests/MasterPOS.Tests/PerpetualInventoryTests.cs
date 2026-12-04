using MasterPOS.Application.Inventory;
using MasterPOS.Application.Purchase;
using MasterPOS.Application.Sales;
using MasterPOS.Domain.Accounting;
using MasterPOS.Infrastructure.Persistence;
using MasterPOS.Tests.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace MasterPOS.Tests;

/// <summary>Perpetual inventory (decision 11/26/2026): stock is carried at
/// value in the ledger, so every stock movement must have a matching money
/// movement. Three pairs pin the model end to end:
///
///  • purchase  → Dr Stock in Hand (value arrives, it is NOT an expense)
///  • sale      → Dr Cost of Goods Sold / Cr Stock in Hand (value leaves at
///                the cost the stock ledger took the quantity at)
///  • count     → Dr Stock Adjustment / Cr Stock in Hand (shrinkage has its
///                own caption rather than hiding inside cost of sales)
///
/// Each test builds its own product in its own warehouse, so the shared test
/// database cannot mask a broken posting.</summary>
[Collection(ApiCollection.Name)]
public class PerpetualInventoryTests(ApiTestFixture fixture)
{
    private HttpClient Client => fixture.AdminClient;

    private async Task<JournalEntry> LoadJournalAsync(Guid? journalId)
    {
        Assert.True(journalId.HasValue, "the document posted no journal entry at all");
        using var scope = fixture.Factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<MasterPosDbContext>();
        return await db.JournalEntries
            .Include(e => e.Lines).ThenInclude(l => l.Account)
            .SingleAsync(e => e.Id == journalId!.Value);
    }

    private async Task PostOpeningStockAsync(Guid warehouseId, Guid productId, decimal quantity, decimal unitCost)
    {
        await Client.PostJsonAsync("/api/inventory/opening-stock", new CreateOpeningStockRequest(
            warehouseId, DateOnly.FromDateTime(DateTime.UtcNow), null, null,
            [new CreateOpeningStockLineRequest(productId, quantity, unitCost)]));
    }

    [Fact]
    public async Task Posting_a_purchase_debits_Stock_in_Hand_instead_of_writing_the_value_off_as_an_expense()
    {
        var unit = await MastersTestHelpers.CreateUnitAsync(Client, "Kg");
        var warehouse = await MastersTestHelpers.CreateWarehouseAsync(Client, fixture.BranchId, "Perpetual Purchase Store");
        var supplier = await MastersTestHelpers.CreatePartyAsync(Client, "Supplier", "Perpetual Purchase Supplier");
        var product = await MastersTestHelpers.CreateProductAsync(
            Client, unit.Id, "Perpetual Bought Item", defaultWarehouseId: warehouse.Id, purchasePrice: 100m);

        var invoice = await (await Client.PostJsonAsync("/api/purchase/invoices", new CreatePurchaseInvoiceRequest(
            supplier.Id, null, DateOnly.FromDateTime(DateTime.UtcNow), null, null))).ReadAsAsync<PurchaseInvoiceDto>();
        await Client.PostJsonAsync($"/api/purchase/invoices/{invoice.Id}/lines",
            new AddPurchaseInvoiceLineRequest(product.Id, unit.Id, 20, 100, 0, 0)); // Rs.2,000
        var posted = await (await Client.PostJsonAsync($"/api/purchase/invoices/{invoice.Id}/post", new { })).ReadAsAsync<PurchaseInvoiceDto>();
        Assert.Equal("Posted", posted.Status);

        using (var scope = fixture.Factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<MasterPosDbContext>();
            var journalId = await db.PurchaseInvoices
                .Where(i => i.Id == invoice.Id)
                .Select(i => i.JournalEntryId)
                .SingleAsync();

            var journal = await LoadJournalAsync(journalId);

            // The whole net lands on the balance sheet…
            var stockLine = Assert.Single(journal.Lines, l => l.Account.Name == "Stock in Hand");
            Assert.Equal(2000m, stockLine.DebitAmount);
            Assert.Equal(0m, stockLine.CreditAmount);

            // …and never reaches the P&L. Sundry Creditors takes the credit.
            Assert.DoesNotContain(journal.Lines, l => l.Account.Name == "Cost of Goods Sold");
            var payable = Assert.Single(journal.Lines, l => l.Account.Name == "Sundry Creditors");
            Assert.Equal(2000m, payable.CreditAmount);
        }
    }

    [Fact]
    public async Task Closing_a_sale_charges_cost_of_sales_and_takes_the_value_out_of_stock()
    {
        var unit = await MastersTestHelpers.CreateUnitAsync(Client, "Pc");
        var warehouse = await MastersTestHelpers.CreateWarehouseAsync(Client, fixture.BranchId, "Perpetual Sale Store");
        var product = await MastersTestHelpers.CreateProductAsync(
            Client, unit.Id, "Perpetual Sold Item", defaultWarehouseId: warehouse.Id,
            purchasePrice: 100m, salePrice: 200m, isVatApplicable: false);
        await PostOpeningStockAsync(warehouse.Id, product.Id, quantity: 10, unitCost: 100m);

        var order = await (await Client.PostJsonAsync("/api/sales/orders",
            new CreateOrderRequest("Takeaway", null, null, null))).ReadAsAsync<OrderDto>();
        await Client.PostJsonAsync($"/api/sales/orders/{order.Id}/lines", new AddOrderLineRequest(product.Id, 3, null));
        var current = await Client.GetJsonAsync<OrderDto>($"/api/sales/orders/{order.Id}");
        await Client.PostJsonAsync($"/api/sales/orders/{order.Id}/payments",
            new AddPaymentRequest(current!.GrandTotalAmount, "Cash", null, null, null, null));
        await Client.PostJsonAsync($"/api/sales/orders/{order.Id}/close-bill", new { billType = "Pan" });

        using (var scope = fixture.Factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<MasterPosDbContext>();
            var journalId = await db.Orders
                .Where(o => o.Id == order.Id)
                .Select(o => o.JournalEntryId)
                .SingleAsync();

            var journal = await LoadJournalAsync(journalId);

            // 3 units x Rs.100 cost — exactly what the stock ledger gave up.
            var cogs = Assert.Single(journal.Lines, l => l.Account.Name == "Cost of Goods Sold");
            Assert.Equal(300m, cogs.DebitAmount);
            var stock = Assert.Single(journal.Lines, l => l.Account.Name == "Stock in Hand");
            Assert.Equal(300m, stock.CreditAmount);

            Assert.Equal(journal.Lines.Sum(l => l.DebitAmount), journal.Lines.Sum(l => l.CreditAmount));
        }
    }

    [Fact]
    public async Task A_count_short_writes_value_down_through_the_Stock_Adjustment_ledger()
    {
        var unit = await MastersTestHelpers.CreateUnitAsync(Client, "Box");
        var warehouse = await MastersTestHelpers.CreateWarehouseAsync(Client, fixture.BranchId, "Perpetual Count Store");
        var product = await MastersTestHelpers.CreateProductAsync(
            Client, unit.Id, "Perpetual Counted Item", defaultWarehouseId: warehouse.Id, purchasePrice: 100m);
        await PostOpeningStockAsync(warehouse.Id, product.Id, quantity: 10, unitCost: 100m);

        // 8 counted against 10 on the books: two units of shrinkage at
        // Rs.100 each = Rs.200 leaving stock through its own expense caption.
        var adjustment = await (await Client.PostJsonAsync("/api/inventory/adjustments",
            new CreateStockAdjustmentRequest(
                warehouse.Id, DateOnly.FromDateTime(DateTime.UtcNow), null, "Cycle count",
                [new CreateStockAdjustmentLineRequest(product.Id, 8)]))).ReadAsAsync<StockAdjustmentDto>();

        using (var scope = fixture.Factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<MasterPosDbContext>();
            var journalId = await db.JournalEntries
                .Where(e => e.Narration != null && e.Narration.Contains(adjustment.AdjustmentNumber))
                .Select(e => e.Id)
                .SingleAsync();

            var journal = await LoadJournalAsync(journalId);

            var shrinkage = Assert.Single(journal.Lines, l => l.Account.Name == "Stock Adjustment");
            Assert.Equal(200m, shrinkage.DebitAmount);
            var stock = Assert.Single(journal.Lines, l => l.Account.Name == "Stock in Hand");
            Assert.Equal(200m, stock.CreditAmount);
            Assert.Equal(journal.Lines.Sum(l => l.DebitAmount), journal.Lines.Sum(l => l.CreditAmount));
        }
    }
}
