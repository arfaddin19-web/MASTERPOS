using System.Net;
using MasterPOS.Application.Inventory;
using MasterPOS.Tests.Testing;

namespace MasterPOS.Tests;

[Collection(ApiCollection.Name)]
public class InventoryTests(ApiTestFixture fixture)
{
    private HttpClient Client => fixture.AdminClient;

    private static CreateOpeningStockRequest Opening(Guid warehouseId, Guid productId, decimal qty, decimal cost, DateOnly date)
        => new(warehouseId, date, null, null, [new CreateOpeningStockLineRequest(productId, qty, cost)]);

    [Fact]
    public async Task Opening_stock_rejects_a_second_call_for_the_same_product_and_warehouse()
    {
        var unit = await MastersTestHelpers.CreateUnitAsync(Client);
        var warehouse = await MastersTestHelpers.CreateWarehouseAsync(Client, fixture.BranchId, "Opening Dup Store");
        var product = await MastersTestHelpers.CreateProductAsync(Client, unit.Id, "Opening Dup Item", defaultWarehouseId: warehouse.Id);
        var today = DateOnly.FromDateTime(DateTime.UtcNow);

        var first = await Client.PostJsonAsync("/api/inventory/opening-stock", Opening(warehouse.Id, product.Id, 50, 100, today));
        Assert.Equal(HttpStatusCode.OK, first.StatusCode);

        var second = await Client.PostJsonAsync("/api/inventory/opening-stock", Opening(warehouse.Id, product.Id, 10, 100, today));
        Assert.Equal(HttpStatusCode.BadRequest, second.StatusCode);
    }

    [Fact]
    public async Task Adjustment_rejects_an_empty_line_list()
    {
        var unit = await MastersTestHelpers.CreateUnitAsync(Client);
        var warehouse = await MastersTestHelpers.CreateWarehouseAsync(Client, fixture.BranchId, "Empty Adj Store");

        var response = await Client.PostJsonAsync("/api/inventory/adjustments", new CreateStockAdjustmentRequest(
            warehouse.Id, DateOnly.FromDateTime(DateTime.UtcNow), null, null, []));

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Fact]
    public async Task Transfer_moves_stock_only_after_receiver_confirmation()
    {
        var unit = await MastersTestHelpers.CreateUnitAsync(Client);
        var from = await MastersTestHelpers.CreateWarehouseAsync(Client, fixture.BranchId, "Transfer From");
        var to = await MastersTestHelpers.CreateWarehouseAsync(Client, fixture.BranchId, "Transfer To");
        var product = await MastersTestHelpers.CreateProductAsync(Client, unit.Id, "Transfer Item", defaultWarehouseId: from.Id);
        var today = DateOnly.FromDateTime(DateTime.UtcNow);
        await Client.PostJsonAsync("/api/inventory/opening-stock", Opening(from.Id, product.Id, 50, 100, today));

        // Draft: number assigned, no movement yet.
        var transfer = await (await Client.PostJsonAsync("/api/inventory/transfers",
            new CreateStockTransferRequest(from.Id, to.Id, today, null, null))).ReadAsAsync<StockTransferDto>();
        Assert.Equal("Draft", transfer.Status);
        Assert.False(string.IsNullOrWhiteSpace(transfer.TransferNumber));

        transfer = await (await Client.PostJsonAsync($"/api/inventory/transfers/{transfer.Id}/lines",
            new AddStockTransferLineRequest(product.Id, unit.Id, 10))).ReadAsAsync<StockTransferDto>();

        // Post/Send moves to InTransit but the stock must NOT move yet.
        var sent = await (await Client.PostJsonAsync($"/api/inventory/transfers/{transfer.Id}/post", new { })).ReadAsAsync<StockTransferDto>();
        Assert.Equal("InTransit", sent.Status);

        var toBalanceBeforeConfirm = await Client.GetJsonAsync<List<StockBalanceDto>>($"/api/inventory/reports/balances?warehouseId={to.Id}");
        Assert.DoesNotContain(toBalanceBeforeConfirm!, b => b.ProductId == product.Id);

        // Receiver confirms: stock leaves 'from' and enters 'to'.
        var confirmed = await (await Client.PostJsonAsync($"/api/inventory/transfers/{transfer.Id}/confirm", new { })).ReadAsAsync<StockTransferDto>();
        Assert.Equal("Completed", confirmed.Status);

        var toBalance = await Client.GetJsonAsync<List<StockBalanceDto>>($"/api/inventory/reports/balances?warehouseId={to.Id}");
        Assert.Equal(10, Assert.Single(toBalance!, b => b.ProductId == product.Id).Balance);

        var fromBalance = await Client.GetJsonAsync<List<StockBalanceDto>>($"/api/inventory/reports/balances?warehouseId={from.Id}");
        Assert.Equal(40, Assert.Single(fromBalance!, b => b.ProductId == product.Id).Balance);

        // A Completed transfer can't be posted or confirmed again.
        var repost = await Client.PostJsonAsync($"/api/inventory/transfers/{transfer.Id}/post", new { });
        Assert.Equal(HttpStatusCode.BadRequest, repost.StatusCode);
        var reconfirm = await Client.PostJsonAsync($"/api/inventory/transfers/{transfer.Id}/confirm", new { });
        Assert.Equal(HttpStatusCode.BadRequest, reconfirm.StatusCode);
    }

    [Fact]
    public async Task Adding_a_line_exceeding_the_source_balance_is_rejected()
    {
        var unit = await MastersTestHelpers.CreateUnitAsync(Client);
        var from = await MastersTestHelpers.CreateWarehouseAsync(Client, fixture.BranchId, "Oversized From");
        var to = await MastersTestHelpers.CreateWarehouseAsync(Client, fixture.BranchId, "Oversized To");
        var product = await MastersTestHelpers.CreateProductAsync(Client, unit.Id, "Oversized Item", defaultWarehouseId: from.Id);
        var today = DateOnly.FromDateTime(DateTime.UtcNow);
        await Client.PostJsonAsync("/api/inventory/opening-stock", Opening(from.Id, product.Id, 5, 100, today));

        var transfer = await (await Client.PostJsonAsync("/api/inventory/transfers",
            new CreateStockTransferRequest(from.Id, to.Id, today, null, null))).ReadAsAsync<StockTransferDto>();

        var add = await Client.PostJsonAsync($"/api/inventory/transfers/{transfer.Id}/lines",
            new AddStockTransferLineRequest(product.Id, unit.Id, 1000));
        Assert.Equal(HttpStatusCode.BadRequest, add.StatusCode);

        var noLines = await (await Client.GetAsync($"/api/inventory/transfers/{transfer.Id}")).ReadAsAsync<StockTransferDto>();
        Assert.Empty(noLines.Lines);
    }

    [Fact]
    public async Task Adding_more_lines_than_the_source_balance_is_rejected()
    {
        var unit = await MastersTestHelpers.CreateUnitAsync(Client);
        var from = await MastersTestHelpers.CreateWarehouseAsync(Client, fixture.BranchId, "Cumulative From");
        var to = await MastersTestHelpers.CreateWarehouseAsync(Client, fixture.BranchId, "Cumulative To");
        var product = await MastersTestHelpers.CreateProductAsync(Client, unit.Id, "Cumulative Item", defaultWarehouseId: from.Id);
        var today = DateOnly.FromDateTime(DateTime.UtcNow);
        await Client.PostJsonAsync("/api/inventory/opening-stock", Opening(from.Id, product.Id, 5, 100, today));

        var transfer = await (await Client.PostJsonAsync("/api/inventory/transfers",
            new CreateStockTransferRequest(from.Id, to.Id, today, null, null))).ReadAsAsync<StockTransferDto>();

        var first = await Client.PostJsonAsync($"/api/inventory/transfers/{transfer.Id}/lines",
            new AddStockTransferLineRequest(product.Id, unit.Id, 3));
        Assert.Equal(HttpStatusCode.OK, first.StatusCode);

        // 5 on hand, 3 already on this voucher, so only 2 remain.
        var second = await Client.PostJsonAsync($"/api/inventory/transfers/{transfer.Id}/lines",
            new AddStockTransferLineRequest(product.Id, unit.Id, 3));
        Assert.Equal(HttpStatusCode.BadRequest, second.StatusCode);
    }

    [Fact]
    public async Task Updating_a_line_to_exceed_the_source_balance_is_rejected()
    {
        var unit = await MastersTestHelpers.CreateUnitAsync(Client);
        var from = await MastersTestHelpers.CreateWarehouseAsync(Client, fixture.BranchId, "Reedit From");
        var to = await MastersTestHelpers.CreateWarehouseAsync(Client, fixture.BranchId, "Reedit To");
        var product = await MastersTestHelpers.CreateProductAsync(Client, unit.Id, "Reedit Item", defaultWarehouseId: from.Id);
        var today = DateOnly.FromDateTime(DateTime.UtcNow);
        await Client.PostJsonAsync("/api/inventory/opening-stock", Opening(from.Id, product.Id, 5, 100, today));

        var transfer = await (await Client.PostJsonAsync("/api/inventory/transfers",
            new CreateStockTransferRequest(from.Id, to.Id, today, null, null))).ReadAsAsync<StockTransferDto>();
        transfer = await (await Client.PostJsonAsync($"/api/inventory/transfers/{transfer.Id}/lines",
            new AddStockTransferLineRequest(product.Id, unit.Id, 3))).ReadAsAsync<StockTransferDto>();

        var edit = await Client.PutJsonAsync($"/api/inventory/transfers/{transfer.Id}/lines/{transfer.Lines[0].Id}",
            new UpdateStockTransferLineRequest(unit.Id, 1000));
        Assert.Equal(HttpStatusCode.BadRequest, edit.StatusCode);
    }

    [Fact]
    public async Task Receiver_confirmation_still_rejects_when_stock_runs_out_after_sending()
    {
        var unit = await MastersTestHelpers.CreateUnitAsync(Client);
        var from = await MastersTestHelpers.CreateWarehouseAsync(Client, fixture.BranchId, "Late-drop From");
        var to = await MastersTestHelpers.CreateWarehouseAsync(Client, fixture.BranchId, "Late-drop To");
        var product = await MastersTestHelpers.CreateProductAsync(Client, unit.Id, "Late-drop Item", defaultWarehouseId: from.Id);
        var today = DateOnly.FromDateTime(DateTime.UtcNow);
        await Client.PostJsonAsync("/api/inventory/opening-stock", Opening(from.Id, product.Id, 5, 100, today));

        var transfer = await (await Client.PostJsonAsync("/api/inventory/transfers",
            new CreateStockTransferRequest(from.Id, to.Id, today, null, null))).ReadAsAsync<StockTransferDto>();
        transfer = await (await Client.PostJsonAsync($"/api/inventory/transfers/{transfer.Id}/lines",
            new AddStockTransferLineRequest(product.Id, unit.Id, 5))).ReadAsAsync<StockTransferDto>();

        // Fits at send time…
        var sent = await Client.PostJsonAsync($"/api/inventory/transfers/{transfer.Id}/post", new { });
        Assert.Equal(HttpStatusCode.OK, sent.StatusCode);

        // …but the stock drops before the receiver confirms.
        // Counted 2 of 5 on the books → −3 variance written off.
        await Client.PostJsonAsync("/api/inventory/adjustments", new CreateStockAdjustmentRequest(
            from.Id, today, null, "Stock drop", [new CreateStockAdjustmentLineRequest(product.Id, 2)]));

        var confirm = await Client.PostJsonAsync($"/api/inventory/transfers/{transfer.Id}/confirm", new { });
        Assert.Equal(HttpStatusCode.BadRequest, confirm.StatusCode);
    }

    [Fact]
    public async Task Adding_a_product_with_no_stock_at_the_source_is_rejected()
    {
        var unit = await MastersTestHelpers.CreateUnitAsync(Client);
        var from = await MastersTestHelpers.CreateWarehouseAsync(Client, fixture.BranchId, "NoStock From");
        var to = await MastersTestHelpers.CreateWarehouseAsync(Client, fixture.BranchId, "NoStock To");
        var product = await MastersTestHelpers.CreateProductAsync(Client, unit.Id, "NoStock Item", defaultWarehouseId: from.Id);
        var today = DateOnly.FromDateTime(DateTime.UtcNow);

        var transfer = await (await Client.PostJsonAsync("/api/inventory/transfers",
            new CreateStockTransferRequest(from.Id, to.Id, today, null, null))).ReadAsAsync<StockTransferDto>();

        var add = await Client.PostJsonAsync($"/api/inventory/transfers/{transfer.Id}/lines",
            new AddStockTransferLineRequest(product.Id, unit.Id, 1));
        Assert.Equal(HttpStatusCode.BadRequest, add.StatusCode);

        var noLines = await (await Client.GetAsync($"/api/inventory/transfers/{transfer.Id}")).ReadAsAsync<StockTransferDto>();
        Assert.Empty(noLines.Lines);
    }

    [Fact]
    public async Task Adjustment_posts_counted_variances_to_the_ledger()
    {
        var unit = await MastersTestHelpers.CreateUnitAsync(Client);
        var warehouse = await MastersTestHelpers.CreateWarehouseAsync(Client, fixture.BranchId, "Adj Store");
        var product = await MastersTestHelpers.CreateProductAsync(Client, unit.Id, "Adj Item", defaultWarehouseId: warehouse.Id);
        var today = DateOnly.FromDateTime(DateTime.UtcNow);
        await Client.PostJsonAsync("/api/inventory/opening-stock", Opening(warehouse.Id, product.Id, 50, 100, today));

        // The count sheet sees the product and its 50 on the books.
        var sheet = await Client.GetJsonAsync<List<StockAdjustmentCountDto>>($"/api/inventory/adjustments/count-sheet?warehouseId={warehouse.Id}");
        var row = Assert.Single(sheet!, r => r.ProductId == product.Id);
        Assert.Equal(50, row.Balance);

        // Physical count found 60 → +10 variance to be posted.
        var created = await (await Client.PostJsonAsync("/api/inventory/adjustments",
            new CreateStockAdjustmentRequest(warehouse.Id, today, null, "Monthly count",
                [new CreateStockAdjustmentLineRequest(product.Id, 60)]))).ReadAsAsync<StockAdjustmentDto>();

        Assert.StartsWith("SA-", created.AdjustmentNumber);
        Assert.Equal("Posted", created.Status);
        var line = Assert.Single(created.Lines);
        Assert.Equal(50, line.SystemQuantity);
        Assert.Equal(60, line.CountedQuantity);
        Assert.Equal(10, line.Variance);

        var balance = await Client.GetJsonAsync<List<StockBalanceDto>>($"/api/inventory/reports/balances?warehouseId={warehouse.Id}");
        Assert.Equal(60, Assert.Single(balance!, b => b.ProductId == product.Id).Balance);

        var ledger = await Client.GetJsonAsync<List<StockLedgerEntryDto>>($"/api/inventory/reports/ledger?productId={product.Id}&warehouseId={warehouse.Id}");
        var adjustmentEntry = Assert.Single(ledger!, e => e.ReferenceType == "Adjustment");
        Assert.Equal(10, adjustmentEntry.QuantityIn);
        Assert.Equal(0, adjustmentEntry.QuantityOut);
    }

    [Fact]
    public async Task Adjustment_with_every_count_matching_is_rejected()
    {
        var unit = await MastersTestHelpers.CreateUnitAsync(Client);
        var warehouse = await MastersTestHelpers.CreateWarehouseAsync(Client, fixture.BranchId, "No-Variance Store");
        var product = await MastersTestHelpers.CreateProductAsync(Client, unit.Id, "No-Variance Item", defaultWarehouseId: warehouse.Id);
        var today = DateOnly.FromDateTime(DateTime.UtcNow);
        await Client.PostJsonAsync("/api/inventory/opening-stock", Opening(warehouse.Id, product.Id, 25, 100, today));

        var response = await Client.PostJsonAsync("/api/inventory/adjustments",
            new CreateStockAdjustmentRequest(warehouse.Id, today, null, null,
                [new CreateStockAdjustmentLineRequest(product.Id, 25)]));

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Fact]
    public async Task Adjustment_rejects_non_held_stock_products()
    {
        var unit = await MastersTestHelpers.CreateUnitAsync(Client);
        var warehouse = await MastersTestHelpers.CreateWarehouseAsync(Client, fixture.BranchId, "NonStock Adj Store");
        var service = await MastersTestHelpers.CreateProductAsync(Client, unit.Id, "NonStock Service", productType: "Service");
        var consumable = await MastersTestHelpers.CreateProductAsync(Client, unit.Id, "NonStock Consumable", productType: "Consumable");
        var today = DateOnly.FromDateTime(DateTime.UtcNow);

        var response = await Client.PostJsonAsync("/api/inventory/adjustments",
            new CreateStockAdjustmentRequest(warehouse.Id, today, null, null,
                [new CreateStockAdjustmentLineRequest(service.Id, 5)]));

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);

        var response2 = await Client.PostJsonAsync("/api/inventory/adjustments",
            new CreateStockAdjustmentRequest(warehouse.Id, today, null, null,
                [new CreateStockAdjustmentLineRequest(consumable.Id, 5)]));

        Assert.Equal(HttpStatusCode.BadRequest, response2.StatusCode);
    }

    [Fact]
    public async Task Adjustment_count_sheet_lists_held_stock_products_only()
    {
        var unit = await MastersTestHelpers.CreateUnitAsync(Client);
        var warehouse = await MastersTestHelpers.CreateWarehouseAsync(Client, fixture.BranchId, "Sheet Store");
        var inventory = await MastersTestHelpers.CreateProductAsync(Client, unit.Id, "Sheet Inventory", defaultWarehouseId: warehouse.Id);
        var raw = await MastersTestHelpers.CreateProductAsync(Client, unit.Id, "Sheet Raw", productType: "Raw", defaultWarehouseId: warehouse.Id);
        var service = await MastersTestHelpers.CreateProductAsync(Client, unit.Id, "Sheet Service", productType: "Service");
        var consumable = await MastersTestHelpers.CreateProductAsync(Client, unit.Id, "Sheet Consumable", productType: "Consumable");
        var today = DateOnly.FromDateTime(DateTime.UtcNow);
        await Client.PostJsonAsync("/api/inventory/opening-stock", Opening(warehouse.Id, inventory.Id, 10, 100, today));

        var sheet = await Client.GetJsonAsync<List<StockAdjustmentCountDto>>($"/api/inventory/adjustments/count-sheet?warehouseId={warehouse.Id}");

        Assert.Contains(sheet!, r => r.ProductId == inventory.Id);
        Assert.Contains(sheet!, r => r.ProductId == raw.Id);          // zero balance — still counted
        Assert.DoesNotContain(sheet!, r => r.ProductId == service.Id);
        Assert.DoesNotContain(sheet!, r => r.ProductId == consumable.Id);
    }

    [Fact]
    public async Task Adjustment_count_sheet_can_be_filtered_to_selected_products()
    {
        var unit = await MastersTestHelpers.CreateUnitAsync(Client);
        var warehouse = await MastersTestHelpers.CreateWarehouseAsync(Client, fixture.BranchId, "Pick Sheet Store");
        var keep = await MastersTestHelpers.CreateProductAsync(Client, unit.Id, "Pick Item A", defaultWarehouseId: warehouse.Id);
        var also = await MastersTestHelpers.CreateProductAsync(Client, unit.Id, "Pick Item B", productType: "Raw", defaultWarehouseId: warehouse.Id);
        var skip = await MastersTestHelpers.CreateProductAsync(Client, unit.Id, "Pick Item C", defaultWarehouseId: warehouse.Id);
        var today = DateOnly.FromDateTime(DateTime.UtcNow);
        await Client.PostJsonAsync("/api/inventory/opening-stock", Opening(warehouse.Id, keep.Id, 7, 100, today));

        var sheet = await Client.GetJsonAsync<List<StockAdjustmentCountDto>>(
            $"/api/inventory/adjustments/count-sheet?warehouseId={warehouse.Id}&productIds={keep.Id},{also.Id}");

        Assert.Equal(2, sheet!.Count);
        Assert.Contains(sheet!, r => r.ProductId == keep.Id && r.Balance == 7);
        Assert.Contains(sheet!, r => r.ProductId == also.Id && r.Balance == 0); // picked, but nothing on the books
        Assert.DoesNotContain(sheet!, r => r.ProductId == skip.Id);
    }

    [Fact]
    public async Task Carry_forward_previews_closing_balances_and_posts_a_reviewed_draft()
    {
        var unit = await MastersTestHelpers.CreateUnitAsync(Client);
        var warehouse = await MastersTestHelpers.CreateWarehouseAsync(Client, fixture.BranchId, "Carry Store");
        var rice = await MastersTestHelpers.CreateProductAsync(Client, unit.Id, "Carry Rice", defaultWarehouseId: warehouse.Id, purchasePrice: 60);
        var dal = await MastersTestHelpers.CreateProductAsync(Client, unit.Id, "Carry Dal", defaultWarehouseId: warehouse.Id, purchasePrice: 70);

        // Open both in the *previous* fiscal year (FY 82/83).
        var lastFy = new DateOnly(2026, 6, 15);
        await Client.PostJsonAsync("/api/inventory/opening-stock", new CreateOpeningStockRequest(
            warehouse.Id, lastFy, null, null,
            [new CreateOpeningStockLineRequest(rice.Id, 10, 60), new CreateOpeningStockLineRequest(dal.Id, 20, 70)]));

        // The carry-forward preview shows those balances as the closing stock
        // of the previous fiscal year — movements in the current fiscal year
        // must NOT leak into the carry-forward.
        var today = DateOnly.FromDateTime(DateTime.UtcNow);
        var extra = await MastersTestHelpers.CreateProductAsync(Client, unit.Id, "Carry Extra", defaultWarehouseId: warehouse.Id, purchasePrice: 80);
        await Client.PostJsonAsync("/api/inventory/opening-stock", Opening(warehouse.Id, extra.Id, 99, 80, today));
        var preview = await Client.GetJsonAsync<CarryForwardPreviewDto>($"/api/inventory/opening-stock/carry-forward?warehouseId={warehouse.Id}&date={today:yyyy-MM-dd}");
        Assert.Equal("82/83", preview!.PreviousFiscalYear);
        Assert.Equal(2, preview.Lines.Count);
        Assert.DoesNotContain(preview.Lines, l => l.ProductId == extra.Id);
        Assert.Equal(10, Assert.Single(preview.Lines, l => l.ProductId == rice.Id).Quantity);
        Assert.Equal(20, Assert.Single(preview.Lines, l => l.ProductId == dal.Id).Quantity);

        // A fiscal year with no transactions carries forward nothing.
        var freshWarehouse = await MastersTestHelpers.CreateWarehouseAsync(Client, fixture.BranchId, "Blank Carry Store");
        var empty = await Client.GetJsonAsync<CarryForwardPreviewDto>($"/api/inventory/opening-stock/carry-forward?warehouseId={freshWarehouse.Id}&date={today:yyyy-MM-dd}");
        Assert.Empty(empty!.Lines);

        // Carry-forward creates a still-editable Draft voucher (no ledger row).
        var draft = await (await Client.PostJsonAsync("/api/inventory/opening-stock/carry-forward",
            new CreateOpeningStockRequest(warehouse.Id, today, null, "Brought forward",
                preview.Lines.Select(l => new CreateOpeningStockLineRequest(l.ProductId, l.Quantity, l.UnitCost)).ToList())))
            .ReadAsAsync<OpeningStockDto>();
        Assert.Equal("Draft", draft.Status);
        Assert.StartsWith("OS-", draft.VoucherNumber);

        var draftLedger = await Client.GetJsonAsync<List<StockLedgerEntryDto>>($"/api/inventory/reports/ledger?productId={rice.Id}&warehouseId={warehouse.Id}");
        Assert.Single(draftLedger!, e => e.ReferenceType == "OpeningStock"); // only the real opening, not the draft

        // Review: halve the rice, drop dal entirely, then post.
        var edited = await (await Client.PutJsonAsync($"/api/inventory/opening-stock/{draft.Id}",
            new CreateOpeningStockRequest(warehouse.Id, today, null, "Brought forward",
                [new CreateOpeningStockLineRequest(rice.Id, 5, 66)]))).ReadAsAsync<OpeningStockDto>();
        Assert.Equal("Draft", edited.Status);
        var line = Assert.Single(edited.Lines);
        Assert.Equal(5, line.Quantity);

        var posted = await (await Client.PostJsonAsync($"/api/inventory/opening-stock/{draft.Id}/post", new { })).ReadAsAsync<OpeningStockDto>();
        Assert.Equal("Posted", posted.Status);

        var balance = await Client.GetJsonAsync<List<StockBalanceDto>>($"/api/inventory/reports/balances?warehouseId={warehouse.Id}");
        Assert.Equal(15, Assert.Single(balance!, b => b.ProductId == rice.Id).Balance); // 10 + 5 carried forward
        Assert.Equal(20, Assert.Single(balance!, b => b.ProductId == dal.Id).Balance);  // only last year's 20
    }

    [Fact]
    public async Task A_posted_opening_stock_cannot_be_posted_again()
    {
        var unit = await MastersTestHelpers.CreateUnitAsync(Client);
        var warehouse = await MastersTestHelpers.CreateWarehouseAsync(Client, fixture.BranchId, "Repost Store");
        var product = await MastersTestHelpers.CreateProductAsync(Client, unit.Id, "Repost Item", defaultWarehouseId: warehouse.Id);
        var today = DateOnly.FromDateTime(DateTime.UtcNow);
        var created = await (await Client.PostJsonAsync("/api/inventory/opening-stock",
            Opening(warehouse.Id, product.Id, 50, 100, today))).ReadAsAsync<OpeningStockDto>();
        Assert.Equal("Posted", created.Status);

        var repost = await Client.PostJsonAsync($"/api/inventory/opening-stock/{created.Id}/post", new { });
        Assert.Equal(HttpStatusCode.BadRequest, repost.StatusCode);

        var edit = await Client.PutJsonAsync($"/api/inventory/opening-stock/{created.Id}",
            new CreateOpeningStockRequest(warehouse.Id, today, null, null, [new CreateOpeningStockLineRequest(product.Id, 5, 100)]));
        Assert.Equal(HttpStatusCode.BadRequest, edit.StatusCode);
    }

    [Fact]
    public async Task Ledger_running_balance_matches_a_hand_computed_sum_of_in_minus_out()
    {
        var unit = await MastersTestHelpers.CreateUnitAsync(Client);
        var warehouse = await MastersTestHelpers.CreateWarehouseAsync(Client, fixture.BranchId, "Running Balance Store");
        var product = await MastersTestHelpers.CreateProductAsync(Client, unit.Id, "Running Balance Item", defaultWarehouseId: warehouse.Id);
        var today = DateOnly.FromDateTime(DateTime.UtcNow);

        await Client.PostJsonAsync("/api/inventory/opening-stock", Opening(warehouse.Id, product.Id, 50, 100, today));
        // Counted 48 of 50 → −2 variance; then counted 58 → +10 variance.
        await Client.PostJsonAsync("/api/inventory/adjustments", new CreateStockAdjustmentRequest(
            warehouse.Id, today, null, "Breakage", [new CreateStockAdjustmentLineRequest(product.Id, 48)]));
        await Client.PostJsonAsync("/api/inventory/adjustments", new CreateStockAdjustmentRequest(
            warehouse.Id, today, null, "Recount", [new CreateStockAdjustmentLineRequest(product.Id, 58)]));

        var ledger = await Client.GetJsonAsync<List<StockLedgerEntryDto>>($"/api/inventory/reports/ledger?productId={product.Id}&warehouseId={warehouse.Id}");
        var expectedBalance = ledger!.Sum(e => e.QuantityIn) - ledger.Sum(e => e.QuantityOut);
        var lastRunningBalance = ledger.OrderBy(e => e.MovementDate).Last().RunningBalance;

        Assert.Equal(58, expectedBalance); // 50 - 2 + 10
        Assert.Equal(expectedBalance, lastRunningBalance);
    }
}
