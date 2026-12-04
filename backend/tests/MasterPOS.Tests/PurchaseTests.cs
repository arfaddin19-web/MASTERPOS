using System.Net;
using MasterPOS.Application.Accounting;
using MasterPOS.Application.Inventory;
using MasterPOS.Application.Purchase;
using MasterPOS.Infrastructure.Persistence;
using MasterPOS.Tests.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace MasterPOS.Tests;

[Collection(ApiCollection.Name)]
public class PurchaseTests(ApiTestFixture fixture)
{
    private HttpClient Client => fixture.AdminClient;

    [Fact]
    public async Task Purchase_invoice_line_math_matches_the_original_design_worked_example()
    {
        var unit = await MastersTestHelpers.CreateUnitAsync(Client, "Bag");
        var warehouse = await MastersTestHelpers.CreateWarehouseAsync(Client, fixture.BranchId, "Purchase Math Store");
        var supplier = await MastersTestHelpers.CreatePartyAsync(Client, "Supplier", "Line Math Supplier");
        var rice = await MastersTestHelpers.CreateProductAsync(Client, unit.Id, "Purchase Rice", productType: "Inventory", defaultWarehouseId: warehouse.Id);

        var invoice = await (await Client.PostJsonAsync("/api/purchase/invoices", new CreatePurchaseInvoiceRequest(
            supplier.Id, null, DateOnly.FromDateTime(DateTime.UtcNow), null, null))).ReadAsAsync<PurchaseInvoiceDto>();

        // 100 x Rs.350 = 35,000 subtotal; 5% discount = 1,750 off, leaving
        // 33,250 taxable; +13% VAT (4,322.50) = Rs.37,572.50.
        var withLine = await (await Client.PostJsonAsync($"/api/purchase/invoices/{invoice.Id}/lines",
            new AddPurchaseInvoiceLineRequest(rice.Id, unit.Id, 100, 350, 5, 13))).ReadAsAsync<PurchaseInvoiceDto>();

        var line = Assert.Single(withLine.Lines);
        Assert.Equal(37572.50m, line.LineAmount);
    }

    [Fact]
    public async Task Posting_an_invoice_moves_stock_but_lines_remain_adjustable()
    {
        var unit = await MastersTestHelpers.CreateUnitAsync(Client);
        var warehouse = await MastersTestHelpers.CreateWarehouseAsync(Client, fixture.BranchId, "Post Test Store");
        var supplier = await MastersTestHelpers.CreatePartyAsync(Client, "Supplier", "Post Test Supplier");
        var product = await MastersTestHelpers.CreateProductAsync(Client, unit.Id, "Postable Item", defaultWarehouseId: warehouse.Id);

        var invoice = await (await Client.PostJsonAsync("/api/purchase/invoices", new CreatePurchaseInvoiceRequest(
            supplier.Id, null, DateOnly.FromDateTime(DateTime.UtcNow), null, null))).ReadAsAsync<PurchaseInvoiceDto>();
        await Client.PostJsonAsync($"/api/purchase/invoices/{invoice.Id}/lines", new AddPurchaseInvoiceLineRequest(product.Id, unit.Id, 20, 100, 0, 0));

        var posted = await (await Client.PostJsonAsync($"/api/purchase/invoices/{invoice.Id}/post", new { })).ReadAsAsync<PurchaseInvoiceDto>();
        Assert.Equal("Posted", posted.Status);

        var ledger = await Client.GetJsonAsync<List<StockLedgerEntryDto>>($"/api/inventory/reports/ledger?productId={product.Id}&warehouseId={warehouse.Id}");
        var purchaseRow = Assert.Single(ledger!, e => e.ReferenceType == "PurchaseInvoice");
        Assert.Equal(20, purchaseRow.QuantityIn);

        // Posted invoices remain adjustable: a new line succeeds and is persisted.
        var afterPost = await (await Client.PostJsonAsync($"/api/purchase/invoices/{invoice.Id}/lines",
            new AddPurchaseInvoiceLineRequest(product.Id, unit.Id, 1, 100, 0, 0))).ReadAsAsync<PurchaseInvoiceDto>();
        Assert.Equal(2, afterPost.Lines.Count);
        Assert.Contains(afterPost.Lines, l => l.Quantity == 1);

        // But cancelling a posted invoice is refused.
        var cancelAfterPost = await Client.PostJsonAsync($"/api/purchase/invoices/{invoice.Id}/cancel", new { });
        Assert.Equal(HttpStatusCode.BadRequest, cancelAfterPost.StatusCode);
    }

    [Fact]
    public async Task Payment_requires_the_invoice_to_be_Posted_then_advances_AmountPaid()
    {
        var unit = await MastersTestHelpers.CreateUnitAsync(Client);
        var warehouse = await MastersTestHelpers.CreateWarehouseAsync(Client, fixture.BranchId, "Payment Test Store");
        var supplier = await MastersTestHelpers.CreatePartyAsync(Client, "Supplier", "Payment Test Supplier");
        var product = await MastersTestHelpers.CreateProductAsync(Client, unit.Id, "Payment Test Item", defaultWarehouseId: warehouse.Id);

        var invoice = await (await Client.PostJsonAsync("/api/purchase/invoices", new CreatePurchaseInvoiceRequest(
            supplier.Id, null, DateOnly.FromDateTime(DateTime.UtcNow), null, null))).ReadAsAsync<PurchaseInvoiceDto>();
        await Client.PostJsonAsync($"/api/purchase/invoices/{invoice.Id}/lines", new AddPurchaseInvoiceLineRequest(product.Id, unit.Id, 10, 100, 0, 0)); // Rs.1000

        // A Draft invoice can't take a payment yet.
        var tooEarly = await Client.PostJsonAsync($"/api/purchase/invoices/{invoice.Id}/payments", new RecordPurchasePaymentRequest(400));
        Assert.Equal(HttpStatusCode.BadRequest, tooEarly.StatusCode);

        await Client.PostJsonAsync($"/api/purchase/invoices/{invoice.Id}/post", new { });

        var paid = await (await Client.PostJsonAsync($"/api/purchase/invoices/{invoice.Id}/payments",
            new RecordPurchasePaymentRequest(400))).ReadAsAsync<PurchaseInvoiceDto>();

        Assert.Equal(400, paid.AmountPaid);
        Assert.Equal(600, paid.AmountRemaining);
    }

    [Fact]
    public async Task Purchase_return_against_a_posted_invoice_reconciles_net_stock()
    {
        var unit = await MastersTestHelpers.CreateUnitAsync(Client, "Kg");
        var warehouse = await MastersTestHelpers.CreateWarehouseAsync(Client, fixture.BranchId, "Return Test Store");
        var supplier = await MastersTestHelpers.CreatePartyAsync(Client, "Supplier", "Return Test Supplier");
        var product = await MastersTestHelpers.CreateProductAsync(Client, unit.Id, "Returnable Item", defaultWarehouseId: warehouse.Id);

        var invoice = await (await Client.PostJsonAsync("/api/purchase/invoices", new CreatePurchaseInvoiceRequest(
            supplier.Id, null, DateOnly.FromDateTime(DateTime.UtcNow), null, null))).ReadAsAsync<PurchaseInvoiceDto>();
        await Client.PostJsonAsync($"/api/purchase/invoices/{invoice.Id}/lines", new AddPurchaseInvoiceLineRequest(product.Id, unit.Id, 100, 350, 0, 0));
        await Client.PostJsonAsync($"/api/purchase/invoices/{invoice.Id}/post", new { });

        var ret = await (await Client.PostJsonAsync("/api/purchase/returns", new CreatePurchaseReturnRequest(
            supplier.Id, invoice.Id, DateOnly.FromDateTime(DateTime.UtcNow), null, "Vat", "Rate", null, null))).ReadAsAsync<PurchaseReturnDto>();
        await Client.PostJsonAsync($"/api/purchase/returns/{ret.Id}/lines", new AddPurchaseReturnLineRequest(product.Id, unit.Id, 5, 350, 0));
        var postedReturn = await (await Client.PostJsonAsync($"/api/purchase/returns/{ret.Id}/post", new { })).ReadAsAsync<PurchaseReturnDto>();
        Assert.Equal("Posted", postedReturn.Status);

        var balances = await Client.GetJsonAsync<List<StockBalanceDto>>($"/api/inventory/reports/balances?warehouseId={warehouse.Id}");
        var balance = Assert.Single(balances!, b => b.ProductId == product.Id);
        Assert.Equal(95, balance.Balance); // 100 in, 5 out.
    }

    [Fact]
    public async Task Non_purchasable_product_types_are_rejected_on_a_purchase_line()
    {
        var unit = await MastersTestHelpers.CreateUnitAsync(Client);
        var supplier = await MastersTestHelpers.CreatePartyAsync(Client, "Supplier", "Reject Test Supplier");
        var service = await MastersTestHelpers.CreateProductAsync(Client, unit.Id, "Non Purchasable Service", productType: "Service");

        var invoice = await (await Client.PostJsonAsync("/api/purchase/invoices", new CreatePurchaseInvoiceRequest(
            supplier.Id, null, DateOnly.FromDateTime(DateTime.UtcNow), null, null))).ReadAsAsync<PurchaseInvoiceDto>();

        var response = await Client.PostJsonAsync($"/api/purchase/invoices/{invoice.Id}/lines",
            new AddPurchaseInvoiceLineRequest(service.Id, unit.Id, 1, 100, 0, 0));

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    // ---- Non-trading expense lines name their own ledger ------------------------
    //
    // The invoice header used to own the expense ledger for every non-trading line.
    // It is now optional: each line carries its own leaf account and the journal
    // posts line by line. These cover the precedence (line beats header), the
    // header no longer re-pointing lines that already chose their own, and the
    // refusal to post a line that somehow has no account at all.

    [Fact]
    public async Task Non_trading_lines_pick_their_own_expense_ledger_and_need_no_invoice_header()
    {
        var unit = await MastersTestHelpers.CreateUnitAsync(Client);
        var supplier = await MastersTestHelpers.CreatePartyAsync(Client, "Supplier", ApiTestFixture.Unique("Line Ledger"));
        var expense = await CreateExpenseAccountAsync(ApiTestFixture.Unique("Freight"));

        var invoice = await (await Client.PostJsonAsync("/api/purchase/invoices", new CreatePurchaseInvoiceRequest(
            supplier.Id, null, DateOnly.FromDateTime(DateTime.UtcNow), null, null, Mode: "NonTrading")))
            .ReadAsAsync<PurchaseInvoiceDto>();

        // No invoice-level ledger was sent, and none is required.
        Assert.Null(invoice!.LedgerAccountId);

        var withLine = await (await Client.PostJsonAsync($"/api/purchase/invoices/{invoice.Id}/lines",
            new AddPurchaseInvoiceLineRequest(null, unit.Id, 2, 250, 0, 0, AccountId: expense.Id, Description: "Freight for the month")))
            .ReadAsAsync<PurchaseInvoiceDto>();

        var line = Assert.Single(withLine!.Lines!);
        Assert.Equal(expense.Id, line.AccountId);
        Assert.Equal(500, line.LineAmount);

        var posted = await (await Client.PostJsonAsync($"/api/purchase/invoices/{invoice.Id}/post", new { })).ReadAsAsync<PurchaseInvoiceDto>();
        Assert.Equal("Posted", posted!.Status);
    }

    [Fact]
    public async Task An_expense_line_with_no_description_is_accepted()
    {
        var unit = await MastersTestHelpers.CreateUnitAsync(Client);
        var supplier = await MastersTestHelpers.CreatePartyAsync(Client, "Supplier", ApiTestFixture.Unique("No Desc"));
        var expense = await CreateExpenseAccountAsync(ApiTestFixture.Unique("Undescribed"));

        var invoice = await (await Client.PostJsonAsync("/api/purchase/invoices", new CreatePurchaseInvoiceRequest(
            supplier.Id, null, DateOnly.FromDateTime(DateTime.UtcNow), null, null, Mode: "NonTrading")))
            .ReadAsAsync<PurchaseInvoiceDto>();

        // An expense line is identified by its ledger (or sub-ledger) now, so the
        // free-text description is optional - it used to be refused server-side.
        var withLine = await (await Client.PostJsonAsync($"/api/purchase/invoices/{invoice!.Id}/lines",
            new AddPurchaseInvoiceLineRequest(null, unit.Id, 3, 100, 0, 0, AccountId: expense.Id)))
            .ReadAsAsync<PurchaseInvoiceDto>();

        var line = Assert.Single(withLine!.Lines!);
        Assert.Equal(expense.Id, line.AccountId);
        Assert.True(string.IsNullOrWhiteSpace(line.Description));
        Assert.Equal(300, line.LineAmount);

        var posted = await (await Client.PostJsonAsync($"/api/purchase/invoices/{invoice.Id}/post", new { })).ReadAsAsync<PurchaseInvoiceDto>();
        Assert.Equal("Posted", posted!.Status);
    }

    [Fact]
    public async Task A_lines_own_expense_ledger_wins_over_the_invoice_header()
    {
        var unit = await MastersTestHelpers.CreateUnitAsync(Client);
        var supplier = await MastersTestHelpers.CreatePartyAsync(Client, "Supplier", ApiTestFixture.Unique("Precedence"));
        var headerLedger = await CreateExpenseAccountAsync(ApiTestFixture.Unique("Header Default"));
        var lineLedger = await CreateExpenseAccountAsync(ApiTestFixture.Unique("Line Own"));

        var invoice = await (await Client.PostJsonAsync("/api/purchase/invoices", new CreatePurchaseInvoiceRequest(
            supplier.Id, null, DateOnly.FromDateTime(DateTime.UtcNow), null, null, Mode: "NonTrading",
            LedgerAccountId: headerLedger.Id)))
            .ReadAsAsync<PurchaseInvoiceDto>();

        var withLine = await (await Client.PostJsonAsync($"/api/purchase/invoices/{invoice.Id}/lines",
            new AddPurchaseInvoiceLineRequest(null, unit.Id, 1, 100, 0, 0, AccountId: lineLedger.Id, Description: "Named on the line")))
            .ReadAsAsync<PurchaseInvoiceDto>();

        var line = Assert.Single(withLine!.Lines!);
        Assert.Equal(lineLedger.Id, line.AccountId);
    }

    [Fact]
    public async Task Updating_the_invoice_header_leaves_existing_expense_lines_alone()
    {
        var unit = await MastersTestHelpers.CreateUnitAsync(Client);
        var supplier = await MastersTestHelpers.CreatePartyAsync(Client, "Supplier", ApiTestFixture.Unique("No Repoint"));
        var chosen = await CreateExpenseAccountAsync(ApiTestFixture.Unique("Chosen"));
        var newHeader = await CreateExpenseAccountAsync(ApiTestFixture.Unique("New Header"));

        var invoice = await (await Client.PostJsonAsync("/api/purchase/invoices", new CreatePurchaseInvoiceRequest(
            supplier.Id, null, DateOnly.FromDateTime(DateTime.UtcNow), null, null, Mode: "NonTrading")))
            .ReadAsAsync<PurchaseInvoiceDto>();
        var withLine = await (await Client.PostJsonAsync($"/api/purchase/invoices/{invoice.Id}/lines",
            new AddPurchaseInvoiceLineRequest(null, unit.Id, 1, 100, 0, 0, AccountId: chosen.Id, Description: "Keeps its account")))
            .ReadAsAsync<PurchaseInvoiceDto>();

        // Changing the invoice ledger used to rewrite every expense line's account.
        var afterHeader = await (await Client.PutJsonAsync($"/api/purchase/invoices/{invoice.Id}", new UpdatePurchaseInvoiceHeaderRequest(
            supplier.Id, DateOnly.FromDateTime(DateTime.UtcNow), null, null, null, null, Mode: "NonTrading",
            LedgerAccountId: newHeader.Id)))
            .ReadAsAsync<PurchaseInvoiceDto>();

        Assert.Equal(newHeader.Id, afterHeader!.LedgerAccountId);
        var line = Assert.Single(afterHeader.Lines!);
        Assert.Equal(chosen.Id, line.AccountId);
    }

    [Fact]
    public async Task An_expense_line_with_no_ledger_anywhere_is_refused()
    {
        var unit = await MastersTestHelpers.CreateUnitAsync(Client);
        var supplier = await MastersTestHelpers.CreatePartyAsync(Client, "Supplier", ApiTestFixture.Unique("No Account"));

        var invoice = await (await Client.PostJsonAsync("/api/purchase/invoices", new CreatePurchaseInvoiceRequest(
            supplier.Id, null, DateOnly.FromDateTime(DateTime.UtcNow), null, null, Mode: "NonTrading")))
            .ReadAsAsync<PurchaseInvoiceDto>();

        // No line account and no invoice fallback to inherit.
        var noAccount = await Client.PostJsonAsync($"/api/purchase/invoices/{invoice.Id}/lines",
            new AddPurchaseInvoiceLineRequest(null, unit.Id, 1, 100, 0, 0, AccountId: null, Description: "Nowhere to post"));
        Assert.Equal(HttpStatusCode.BadRequest, noAccount.StatusCode);

        // A group is not postable either — the line has to name a leaf.
        var group = await Client.PostJsonAsync("/api/accounting/chart-of-accounts",
            new UpsertChartOfAccountRequest(ApiTestFixture.Unique("Group"), "Expense", null, true));
        var groupAccount = await group.ReadAsAsync<ChartOfAccountDto>();

        var onGroup = await Client.PostJsonAsync($"/api/purchase/invoices/{invoice.Id}/lines",
            new AddPurchaseInvoiceLineRequest(null, unit.Id, 1, 100, 0, 0, AccountId: groupAccount.Id, Description: "Points at a group"));
        Assert.Equal(HttpStatusCode.BadRequest, onGroup.StatusCode);
    }

    [Fact]
    public async Task Posting_refuses_an_expense_line_that_has_no_ledger_account()
    {
        var unit = await MastersTestHelpers.CreateUnitAsync(Client);
        var supplier = await MastersTestHelpers.CreatePartyAsync(Client, "Supplier", ApiTestFixture.Unique("Legacy Null"));
        var expense = await CreateExpenseAccountAsync(ApiTestFixture.Unique("Legacy"));

        var invoice = await (await Client.PostJsonAsync("/api/purchase/invoices", new CreatePurchaseInvoiceRequest(
            supplier.Id, null, DateOnly.FromDateTime(DateTime.UtcNow), null, null, Mode: "NonTrading")))
            .ReadAsAsync<PurchaseInvoiceDto>();
        await Client.PostJsonAsync($"/api/purchase/invoices/{invoice.Id}/lines",
            new AddPurchaseInvoiceLineRequest(null, unit.Id, 1, 100, 0, 0, AccountId: expense.Id, Description: "Legacy row"));

        // Reproduce a row written before lines carried their own account: null
        // AccountId and no invoice fallback. Posting must refuse rather than
        // quietly push the amount to Purchases / Cost of Goods Sold.
        using (var scope = fixture.Factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<MasterPosDbContext>();
            await db.Database.ExecuteSqlRawAsync(
                "UPDATE Purchase.PurchaseInvoiceLines SET AccountId = NULL WHERE PurchaseInvoiceId = {0}", invoice!.Id);
        }

        var post = await Client.PostJsonAsync($"/api/purchase/invoices/{invoice.Id}/post", new { });
        Assert.Equal(HttpStatusCode.BadRequest, post.StatusCode);
    }

    /// <summary>A unique leaf Expense account — the thing an expense line posts to.</summary>
    private async Task<ChartOfAccountDto> CreateExpenseAccountAsync(string name)
    {
        var created = await Client.PostJsonAsync("/api/accounting/chart-of-accounts",
            new UpsertChartOfAccountRequest(name, "Expense", null, false));
        return await created.ReadAsAsync<ChartOfAccountDto>();
    }
}
