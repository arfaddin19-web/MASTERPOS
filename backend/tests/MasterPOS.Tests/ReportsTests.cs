using MasterPOS.Application.Inventory;
using MasterPOS.Application.Purchase;
using MasterPOS.Application.Reports;
using MasterPOS.Application.Sales;
using MasterPOS.Tests.Testing;

namespace MasterPOS.Tests;

/// <summary>
/// All tests in <see cref="ApiCollection"/> share one database, so a report
/// endpoint that sums "everything in a date range" sees every other test's
/// data too. These tests assert the *delta* a known transaction produces —
/// snapshot before, do the thing, snapshot after — rather than an absolute
/// total, so they hold regardless of what else ran earlier in the suite or
/// what order the test runner picks.
/// </summary>
[Collection(ApiCollection.Name)]
public class ReportsTests(ApiTestFixture fixture)
{
    private HttpClient Client => fixture.AdminClient;
    private static string TodayRange => $"fromDate={DateOnly.FromDateTime(DateTime.UtcNow):yyyy-MM-dd}&toDate={DateOnly.FromDateTime(DateTime.UtcNow):yyyy-MM-dd}";

    [Fact]
    public async Task Sales_summary_reflects_exactly_one_new_Paid_order()
    {
        var unit = await MastersTestHelpers.CreateUnitAsync(Client);
        var warehouse = await MastersTestHelpers.CreateWarehouseAsync(Client, fixture.BranchId, "Report Sales Store");
        var product = await MastersTestHelpers.CreateProductAsync(Client, unit.Id, "Report Sales Item", defaultWarehouseId: warehouse.Id, salePrice: 200, isVatApplicable: true);
        await Client.PostJsonAsync("/api/inventory/opening-stock", new CreateOpeningStockRequest(warehouse.Id, DateOnly.FromDateTime(DateTime.UtcNow), null, null, [new CreateOpeningStockLineRequest(product.Id, 10, 100)]));

        var before = await Client.GetJsonAsync<SalesSummaryDto>($"/api/reports/sales-summary?{TodayRange}");

        var order = await (await Client.PostJsonAsync("/api/sales/orders", new CreateOrderRequest("Takeaway", null, null, null))).ReadAsAsync<OrderDto>();
        await Client.PostJsonAsync($"/api/sales/orders/{order.Id}/lines", new AddOrderLineRequest(product.Id, 1, null));
        var current = await Client.GetJsonAsync<OrderDto>($"/api/sales/orders/{order.Id}");
        await Client.PostJsonAsync($"/api/sales/orders/{order.Id}/payments", new AddPaymentRequest(current!.GrandTotalAmount, "Cash", null, null, null, null));
        await Client.PostJsonAsync($"/api/sales/orders/{order.Id}/close-bill", new { billType = "Pan" });

        var after = await Client.GetJsonAsync<SalesSummaryDto>($"/api/reports/sales-summary?{TodayRange}");

        Assert.Equal(before!.OrderCount + 1, after!.OrderCount);
        Assert.Equal(before.GrandTotal + current.GrandTotalAmount, after.GrandTotal);
    }

    [Fact]
    public async Task Purchase_summary_reflects_exactly_one_newly_posted_invoice()
    {
        var unit = await MastersTestHelpers.CreateUnitAsync(Client);
        var warehouse = await MastersTestHelpers.CreateWarehouseAsync(Client, fixture.BranchId, "Report Purchase Store");
        var supplier = await MastersTestHelpers.CreatePartyAsync(Client, "Supplier", "Report Purchase Supplier");
        var product = await MastersTestHelpers.CreateProductAsync(Client, unit.Id, "Report Purchase Item", defaultWarehouseId: warehouse.Id);

        var before = await Client.GetJsonAsync<PurchaseSummaryDto>($"/api/reports/purchase-summary?{TodayRange}");

        var invoice = await (await Client.PostJsonAsync("/api/purchase/invoices", new CreatePurchaseInvoiceRequest(
            supplier.Id, null, DateOnly.FromDateTime(DateTime.UtcNow), null, null))).ReadAsAsync<PurchaseInvoiceDto>();
        await Client.PostJsonAsync($"/api/purchase/invoices/{invoice.Id}/lines", new AddPurchaseInvoiceLineRequest(product.Id, unit.Id, 10, 500, 0, 0)); // Rs.5000
        var posted = await (await Client.PostJsonAsync($"/api/purchase/invoices/{invoice.Id}/post", new { })).ReadAsAsync<PurchaseInvoiceDto>();

        var after = await Client.GetJsonAsync<PurchaseSummaryDto>($"/api/reports/purchase-summary?{TodayRange}");

        Assert.Equal(before!.InvoiceCount + 1, after!.InvoiceCount);
        Assert.Equal(before.InvoiceTotal + posted.GrandTotalAmount, after.InvoiceTotal);
    }

    [Fact]
    public async Task Stock_valuation_increases_by_exactly_the_opening_stock_just_recorded()
    {
        var unit = await MastersTestHelpers.CreateUnitAsync(Client);
        var warehouse = await MastersTestHelpers.CreateWarehouseAsync(Client, fixture.BranchId, "Report Valuation Store");
        // The stock-valuation report values balances at the product master's
        // own PurchasePrice, not the per-entry unit cost passed to opening
        // stock — so the two must agree for a predictable delta here.
        var product = await MastersTestHelpers.CreateProductAsync(Client, unit.Id, "Report Valuation Item", defaultWarehouseId: warehouse.Id, purchasePrice: 75);

        var before = await Client.GetJsonAsync<StockValuationDto>("/api/reports/stock-valuation");

        await Client.PostJsonAsync("/api/inventory/opening-stock", new CreateOpeningStockRequest(warehouse.Id, DateOnly.FromDateTime(DateTime.UtcNow), null, null, [new CreateOpeningStockLineRequest(product.Id, 20, 75)])); // Rs.1500

        var after = await Client.GetJsonAsync<StockValuationDto>("/api/reports/stock-valuation");

        Assert.Equal(before!.TotalValue + 1500, after!.TotalValue);
    }

    [Fact]
    public async Task Vat_summary_nets_sales_VAT_collected_against_purchase_VAT_paid()
    {
        var vatSummary = await Client.GetJsonAsync<VatSummaryDto>($"/api/reports/vat-summary?{TodayRange}");

        // Not a specific-value assertion (shared-database totals aren't
        // reliably reproducible), but the report's own arithmetic must hold:
        // whatever it reports as net payable is exactly collected minus paid.
        Assert.Equal(vatSummary!.SalesVatCollected - vatSummary.PurchaseVatPaid, vatSummary.NetVatPayable);
    }

    [Fact]
    public async Task Sales_collection_includes_the_new_Cash_payment_by_bill_and_by_mode()
    {
        var unit = await MastersTestHelpers.CreateUnitAsync(Client);
        var warehouse = await MastersTestHelpers.CreateWarehouseAsync(Client, fixture.BranchId, "Report Collection Store");
        var product = await MastersTestHelpers.CreateProductAsync(Client, unit.Id, "Report Collection Item", defaultWarehouseId: warehouse.Id, salePrice: 100);
        await Client.PostJsonAsync("/api/inventory/opening-stock", new CreateOpeningStockRequest(warehouse.Id, DateOnly.FromDateTime(DateTime.UtcNow), null, null, [new CreateOpeningStockLineRequest(product.Id, 10, 10)]));

        var before = await Client.GetJsonAsync<SalesCollectionDto>($"/api/reports/sales-collection?{TodayRange}");
        var beforeMode = before!.ByMode.FirstOrDefault(m => m.PaymentMode == "Cash")?.Amount ?? 0m;

        var order = await (await Client.PostJsonAsync("/api/sales/orders", new CreateOrderRequest("Takeaway", null, null, null))).ReadAsAsync<OrderDto>();
        await Client.PostJsonAsync($"/api/sales/orders/{order.Id}/lines", new AddOrderLineRequest(product.Id, 1, null));
        var current = await Client.GetJsonAsync<OrderDto>($"/api/sales/orders/{order.Id}");
        await Client.PostJsonAsync($"/api/sales/orders/{order.Id}/payments", new AddPaymentRequest(current!.GrandTotalAmount, "Cash", null, null, null, null));
        await Client.PostJsonAsync($"/api/sales/orders/{order.Id}/close-bill", new { billType = "Pan" });
        // close-bill stamps the IRD serial on BillNo and leaves OrderNumber as
        // the internal ORD-… id, so the report can be matched against the order.
        var closed = await Client.GetJsonAsync<OrderDto>($"/api/sales/orders/{order.Id}");

        var after = await Client.GetJsonAsync<SalesCollectionDto>($"/api/reports/sales-collection?{TodayRange}");

        Assert.Equal(before.Rows.Count + 1, after!.Rows.Count);
        Assert.Equal(beforeMode + current.GrandTotalAmount, after.ByMode.First(m => m.PaymentMode == "Cash").Amount);
        Assert.Contains(after.Rows, r => r.OrderNumber == closed.OrderNumber && r.PaymentMode == "Cash" && r.Amount == current.GrandTotalAmount);
    }

    [Fact]
    public async Task Sales_book_adds_one_bill_for_the_new_Paid_order()
    {
        var unit = await MastersTestHelpers.CreateUnitAsync(Client);
        var warehouse = await MastersTestHelpers.CreateWarehouseAsync(Client, fixture.BranchId, "Report Book Store");
        var product = await MastersTestHelpers.CreateProductAsync(Client, unit.Id, "Report Book Item", defaultWarehouseId: warehouse.Id, salePrice: 250);
        await Client.PostJsonAsync("/api/inventory/opening-stock", new CreateOpeningStockRequest(warehouse.Id, DateOnly.FromDateTime(DateTime.UtcNow), null, null, [new CreateOpeningStockLineRequest(product.Id, 10, 20)]));

        var before = await Client.GetJsonAsync<SalesBookDto>($"/api/reports/sales-book?{TodayRange}");

        var order = await (await Client.PostJsonAsync("/api/sales/orders", new CreateOrderRequest("Counter", null, null, null))).ReadAsAsync<OrderDto>();

        await Client.PostJsonAsync($"/api/sales/orders/{order.Id}/lines", new AddOrderLineRequest(product.Id, 2, null));
        var current = await Client.GetJsonAsync<OrderDto>($"/api/sales/orders/{order.Id}");
        await Client.PostJsonAsync($"/api/sales/orders/{order.Id}/payments", new AddPaymentRequest(current!.GrandTotalAmount, "Cash", null, null, null, null));
        await Client.PostJsonAsync($"/api/sales/orders/{order.Id}/close-bill", new { billType = "Pan" });

        var after = await Client.GetJsonAsync<SalesBookDto>($"/api/reports/sales-book?{TodayRange}");

        var added = after!.Rows.First(r => r.OrderId == order.Id);
        Assert.Equal(before.RowCount + 1, after.RowCount);
        Assert.Equal(current.GrandTotalAmount, added.GrandTotal);
        Assert.Equal(1, added.LineCount);
    }

    [Fact]
    public async Task Vat_register_includes_the_bill_number_of_a_newly_closed_order()
    {
        var unit = await MastersTestHelpers.CreateUnitAsync(Client);
        var warehouse = await MastersTestHelpers.CreateWarehouseAsync(Client, fixture.BranchId, "Report Vat Register Store");
        var product = await MastersTestHelpers.CreateProductAsync(Client, unit.Id, "Report Vat Register Item", defaultWarehouseId: warehouse.Id, salePrice: 200, isVatApplicable: true);
        await Client.PostJsonAsync("/api/inventory/opening-stock", new CreateOpeningStockRequest(warehouse.Id, DateOnly.FromDateTime(DateTime.UtcNow), null, null, [new CreateOpeningStockLineRequest(product.Id, 10, 100)]));

        var order = await (await Client.PostJsonAsync("/api/sales/orders", new CreateOrderRequest("Takeaway", null, null, null))).ReadAsAsync<OrderDto>();
        await Client.PostJsonAsync($"/api/sales/orders/{order.Id}/lines", new AddOrderLineRequest(product.Id, 1, null));
        var current = await Client.GetJsonAsync<OrderDto>($"/api/sales/orders/{order.Id}");
        await Client.PostJsonAsync($"/api/sales/orders/{order.Id}/payments", new AddPaymentRequest(current!.GrandTotalAmount, "Cash", null, null, null, null));
        await Client.PostJsonAsync($"/api/sales/orders/{order.Id}/close-bill", new { billType = "Vat" });

        var closed = await Client.GetJsonAsync<OrderDto>($"/api/sales/orders/{order.Id}");
        Assert.False(string.IsNullOrWhiteSpace(closed!.BillNo));

        var register = await Client.GetJsonAsync<VatSalesRegisterDto>($"/api/reports/vat-sales-register?{TodayRange}");

        Assert.Contains(register!.Rows, r => r.InvoiceNo == closed.BillNo);
    }

    [Fact]
    public async Task Sales_profitability_accounts_for_the_new_item_revenue_and_cogs()
    {
        var unit = await MastersTestHelpers.CreateUnitAsync(Client);
        var warehouse = await MastersTestHelpers.CreateWarehouseAsync(Client, fixture.BranchId, "Report Profit Store");
        // PurchasePrice drives both opening-cost and the report's COGS line.
        var product = await MastersTestHelpers.CreateProductAsync(Client, unit.Id, "Report Profit Item", defaultWarehouseId: warehouse.Id, salePrice: 300, purchasePrice: 120);
        await Client.PostJsonAsync("/api/inventory/opening-stock", new CreateOpeningStockRequest(warehouse.Id, DateOnly.FromDateTime(DateTime.UtcNow), null, null, [new CreateOpeningStockLineRequest(product.Id, 10, 120)]));

        var before = await Client.GetJsonAsync<SalesProfitabilityDto>($"/api/reports/sales-profitability?{TodayRange}");

        var order = await (await Client.PostJsonAsync("/api/sales/orders", new CreateOrderRequest("Takeaway", null, null, null))).ReadAsAsync<OrderDto>();
        await Client.PostJsonAsync($"/api/sales/orders/{order.Id}/lines", new AddOrderLineRequest(product.Id, 1, null));
        var current = await Client.GetJsonAsync<OrderDto>($"/api/sales/orders/{order.Id}");
        await Client.PostJsonAsync($"/api/sales/orders/{order.Id}/payments", new AddPaymentRequest(current!.GrandTotalAmount, "Cash", null, null, null, null));
        await Client.PostJsonAsync($"/api/sales/orders/{order.Id}/close-bill", new { billType = "Pan" });

        var after = await Client.GetJsonAsync<SalesProfitabilityDto>($"/api/reports/sales-profitability?{TodayRange}");

        var row = after!.Rows.First(r => r.ProductId == product.Id);
        Assert.Equal(before.Rows.Count + 1, after.Rows.Count);
        Assert.Equal(1, row.Quantity);
        Assert.Equal(current.SubTotalAmount, row.Revenue);
        Assert.Equal(120, row.Cogs);
        Assert.Equal(current.SubTotalAmount - 120, row.GrossProfit);
    }

    [Fact]
    public async Task Sales_itemwise_lists_every_sold_line_of_the_new_Paid_order()
    {
        var unit = await MastersTestHelpers.CreateUnitAsync(Client);
        var warehouse = await MastersTestHelpers.CreateWarehouseAsync(Client, fixture.BranchId, "Report Itemwise Store");
        var product = await MastersTestHelpers.CreateProductAsync(Client, unit.Id, "Report Itemwise Item", defaultWarehouseId: warehouse.Id, salePrice: 220);
        await Client.PostJsonAsync("/api/inventory/opening-stock", new CreateOpeningStockRequest(warehouse.Id, DateOnly.FromDateTime(DateTime.UtcNow), null, null, [new CreateOpeningStockLineRequest(product.Id, 10, 30)]));

        var before = await Client.GetJsonAsync<SalesItemwiseDto>($"/api/reports/sales-itemwise?{TodayRange}");

        var order = await (await Client.PostJsonAsync("/api/sales/orders", new CreateOrderRequest("Counter", null, null, null))).ReadAsAsync<OrderDto>();
        await Client.PostJsonAsync($"/api/sales/orders/{order.Id}/lines", new AddOrderLineRequest(product.Id, 2, null));
        var current = await Client.GetJsonAsync<OrderDto>($"/api/sales/orders/{order.Id}");
        await Client.PostJsonAsync($"/api/sales/orders/{order.Id}/payments", new AddPaymentRequest(current!.GrandTotalAmount, "Cash", null, null, null, null));
        await Client.PostJsonAsync($"/api/sales/orders/{order.Id}/close-bill", new { billType = "Pan" });
        var closed = await Client.GetJsonAsync<OrderDto>($"/api/sales/orders/{order.Id}");

        var after = await Client.GetJsonAsync<SalesItemwiseDto>($"/api/reports/sales-itemwise?{TodayRange}");

        var added = after!.Lines.Where(l => l.ProductId == product.Id).ToArray();
        Assert.Equal(before!.Lines.Count + 1, after.Lines.Count);
        Assert.Single(added);
        Assert.Equal(2, added[0].Quantity);
        Assert.Equal(440, added[0].Amount);
        Assert.Equal(closed!.BillNo, added[0].BillNo);
    }

    [Fact]
    public async Task Purchase_book_adds_one_invoice_for_the_newly_posted_purchase()
    {
        var unit = await MastersTestHelpers.CreateUnitAsync(Client);
        var warehouse = await MastersTestHelpers.CreateWarehouseAsync(Client, fixture.BranchId, "Report PBook Store");
        var supplier = await MastersTestHelpers.CreatePartyAsync(Client, "Supplier", "Report PBook Supplier");
        var product = await MastersTestHelpers.CreateProductAsync(Client, unit.Id, "Report PBook Item", defaultWarehouseId: warehouse.Id);

        var before = await Client.GetJsonAsync<PurchaseBookDto>($"/api/reports/purchase-book?{TodayRange}");

        var invoice = await (await Client.PostJsonAsync("/api/purchase/invoices", new CreatePurchaseInvoiceRequest(
            supplier.Id, null, DateOnly.FromDateTime(DateTime.UtcNow), null, null))).ReadAsAsync<PurchaseInvoiceDto>();
        await Client.PostJsonAsync($"/api/purchase/invoices/{invoice.Id}/lines", new AddPurchaseInvoiceLineRequest(product.Id, unit.Id, 5, 200, 0, 0)); // Rs.1000
        var posted = await (await Client.PostJsonAsync($"/api/purchase/invoices/{invoice.Id}/post", new { })).ReadAsAsync<PurchaseInvoiceDto>();

        var after = await Client.GetJsonAsync<PurchaseBookDto>($"/api/reports/purchase-book?{TodayRange}");

        var added = after!.Rows.First(r => r.InvoiceId == invoice.Id);
        Assert.Equal(before.RowCount + 1, after.RowCount);
        Assert.Equal(posted.GrandTotalAmount, added.GrandTotal);
        Assert.Equal(1, added.LineCount);
    }

    [Fact]
    public async Task Party_ledger_all_parties_hides_parties_without_movement_but_keeps_moved_ones()
    {
        var unit = await MastersTestHelpers.CreateUnitAsync(Client);
        var warehouse = await MastersTestHelpers.CreateWarehouseAsync(Client, fixture.BranchId, "Report PartyLedger Store");
        var supplierNoMovement = await MastersTestHelpers.CreatePartyAsync(Client, "Supplier", "Report PL No-Movement Supplier");
        var supplierMoved = await MastersTestHelpers.CreatePartyAsync(Client, "Supplier", "Report PL Moved Supplier");
        var product = await MastersTestHelpers.CreateProductAsync(Client, unit.Id, "Report PartyLedger Item", defaultWarehouseId: warehouse.Id);

        var invoice = await (await Client.PostJsonAsync("/api/purchase/invoices", new CreatePurchaseInvoiceRequest(
            supplierMoved.Id, null, DateOnly.FromDateTime(DateTime.UtcNow), null, null))).ReadAsAsync<PurchaseInvoiceDto>();
        await Client.PostJsonAsync($"/api/purchase/invoices/{invoice.Id}/lines", new AddPurchaseInvoiceLineRequest(product.Id, unit.Id, 2, 100, 0, 0));
        await Client.PostJsonAsync($"/api/purchase/invoices/{invoice.Id}/post", new { });

        var report = await Client.GetJsonAsync<PartyLedgerDto>($"/api/reports/party-ledger?{TodayRange}");

        var moved = report!.Sections.FirstOrDefault(s => s.PartyId == supplierMoved.Id);
        Assert.NotNull(moved);
        Assert.NotEmpty(moved.Rows);
        Assert.DoesNotContain(report.Sections, s => s.PartyId == supplierNoMovement.Id);
    }

    [Fact]
    public async Task Cash_book_arithmetic_holds_and_receipts_are_reportable()
    {
        var unit = await MastersTestHelpers.CreateUnitAsync(Client);
        var warehouse = await MastersTestHelpers.CreateWarehouseAsync(Client, fixture.BranchId, "Report CashBook Store");
        var product = await MastersTestHelpers.CreateProductAsync(Client, unit.Id, "Report CashBook Item", defaultWarehouseId: warehouse.Id, salePrice: 150);
        await Client.PostJsonAsync("/api/inventory/opening-stock", new CreateOpeningStockRequest(warehouse.Id, DateOnly.FromDateTime(DateTime.UtcNow), null, null, [new CreateOpeningStockLineRequest(product.Id, 10, 20)]));

        var before = await Client.GetJsonAsync<CashBookDto>($"/api/reports/cash-book?{TodayRange}");

        var order = await (await Client.PostJsonAsync("/api/sales/orders", new CreateOrderRequest("Counter", null, null, null))).ReadAsAsync<OrderDto>();
        await Client.PostJsonAsync($"/api/sales/orders/{order.Id}/lines", new AddOrderLineRequest(product.Id, 1, null));
        var current = await Client.GetJsonAsync<OrderDto>($"/api/sales/orders/{order.Id}");
        await Client.PostJsonAsync($"/api/sales/orders/{order.Id}/payments", new AddPaymentRequest(current!.GrandTotalAmount, "Cash", null, null, null, null));
        await Client.PostJsonAsync($"/api/sales/orders/{order.Id}/close-bill", new { billType = "Pan" });

        var after = await Client.GetJsonAsync<CashBookDto>($"/api/reports/cash-book?{TodayRange}");

        Assert.Equal(before!.TotalDebit + current.GrandTotalAmount, after!.TotalDebit);
        Assert.Equal(before.OpeningBalance + before.TotalDebit - before.TotalCredit + current.GrandTotalAmount, after.ClosingBalance);
    }
}
