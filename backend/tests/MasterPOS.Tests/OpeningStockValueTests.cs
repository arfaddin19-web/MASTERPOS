using System.Net;
using System.Net.Http.Headers;
using MasterPOS.Application.Auth;
using MasterPOS.Application.Inventory;
using MasterPOS.Application.Masters;
using MasterPOS.Application.Setup;
using MasterPOS.Infrastructure.Persistence;
using MasterPOS.Tests.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace MasterPOS.Tests;

/// <summary>The one-time perpetual-inventory cutover entry (Dr Stock in Hand /
/// Cr Capital Account), on its own throwaway database.
///
/// Fresh DB because the contract under test is "exactly once, ever": the
/// shared fixture database accumulates Stock in Hand journal lines from other
/// tests (every purchase and sale posts them), which would trip the
/// anti-double-count guard before this test ever got to exercise the posting
/// path. On a virgin database the full lifecycle runs deterministically:
/// preview → post → journal → refused twice → receipt stays a fixed snapshot
/// while stock and prices keep moving.</summary>
[Collection(ApiCollection.Name)]
public class OpeningStockValueTests : IDisposable
{
    private readonly ApiTestFixture _fixture;
    private readonly string _dbName;
    private readonly string _tag;

    public OpeningStockValueTests(ApiTestFixture fixture)
    {
        _fixture = fixture;
        _tag = Guid.NewGuid().ToString("N")[..8];
        _dbName = $"MasterPOSTests_OSV_{_tag}";
    }

    /// <summary>Same server as the fixture, different (fresh) database —
    /// Pooling=false so no pooled connection survives to block the DROP in
    /// Dispose (same trick as PrintAgentFlowTests / CloudSetupSlugTests).</summary>
    private string FreshConnectionString()
    {
        var builder = new Microsoft.Data.SqlClient.SqlConnectionStringBuilder(
            ApiTestFixture.ConnectionString)
        {
            InitialCatalog = _dbName,
            Pooling = false,
        };
        return builder.ConnectionString;
    }

    [Fact]
    public async Task Opening_stock_value_posts_once_holds_a_snapshot_and_refuses_a_second_posting()
    {
        var connectionString = FreshConnectionString();

        // Schema BEFORE the host boots (hosted services query on startup —
        // same reason as ApiTestFixture).
        var schemaOptions = new DbContextOptionsBuilder<MasterPosDbContext>()
            .UseSqlServer(connectionString)
            .Options;
        using (var schemaDb = new MasterPosDbContext(schemaOptions))
        {
            await ApiTestFixture.EnsureSchemaAsync(schemaDb);
        }

        using var host = _fixture.CreateModeHost("OnPrem", connectionString);
        var client = host.CreateClient();

        // ---- a shop exists (first-run wizard) ----
        var username = $"osv-{_tag}";
        var setupResponse = await client.PostJsonAsync("/api/setup", new SetupCompanyRequest(
            CompanyName: $"ZZ Opening Value {_tag}",
            RegisteredName: null,
            BusinessType: "Cafe",
            PanNumber: null,
            TaxRegistrationType: "Vat",
            VatRegistrationNumber: null,
            VatRatePercent: 13,
            PayrollEnabled: false,
            TdsEnabled: true,
            BillingEnabled: true,
            BillPrintingEnabled: true,
            BranchName: "Main Branch",
            City: null,
            Address: null,
            Phone: null,
            PaymentModes: null,
            Printers: null,
            AdminFullName: "Opening Value Owner",
            AdminUsername: username,
            AdminPassword: "OpeningPass!123",
            AdminEmail: null));
        Assert.Equal(HttpStatusCode.OK, setupResponse.StatusCode);

        var login = await client.PostJsonAsync("/api/auth/login", new
        {
            username,
            password = "OpeningPass!123",
        });
        Assert.Equal(HttpStatusCode.OK, login.StatusCode);
        var session = await login.ReadAsAsync<LoginResponse>();

        var admin = host.CreateClient();
        admin.DefaultRequestHeaders.Authorization =
            new AuthenticationHeaderValue("Bearer", session.AccessToken);

        Guid branchId;
        using (var scope = host.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<MasterPosDbContext>();
            branchId = (await db.Branches.SingleAsync(b => b.Name == "Main Branch")).Id;
        }

        // ---- the shelf: 10 units at Rs.100 ----
        var today = DateOnly.FromDateTime(DateTime.UtcNow);
        var unit = await MastersTestHelpers.CreateUnitAsync(admin, "Kg");
        var warehouse = await MastersTestHelpers.CreateWarehouseAsync(admin, branchId, "Opening Value Store");
        // A fresh company ships with AutoGenerateItemCode = true, which derives
        // the item code from the product group — so the group comes first.
        var group = await (await admin.PostJsonAsync("/api/masters/groups",
            new { name = ApiTestFixture.Unique("Opening Group") })).ReadAsAsync<ProductGroupDto>();
        var product = await CreateProductOrFailAsync(admin, unit.Id, warehouse.Id, group.Id, "Opening Value Item", 100m);
        await admin.PostJsonAsync("/api/inventory/opening-stock", new CreateOpeningStockRequest(
            warehouse.Id, today, null, null, [new CreateOpeningStockLineRequest(product.Id, 10, 100)]));

        // 1) PREVIEW — nothing written, everything on screen for the review.
        var preview = await admin.GetJsonAsync<OpeningStockValueDto>(
            $"/api/inventory/reports/opening-stock-value?date={today:yyyy-MM-dd}");
        Assert.NotNull(preview);
        Assert.False(preview!.Posted);
        Assert.Equal(1, preview.ProductCount);
        Assert.Equal(10m, preview.TotalQuantity);
        Assert.Equal(1000m, preview.TotalValue);
        var warehouseRow = Assert.Single(preview.Warehouses);
        Assert.Equal(warehouse.Id, warehouseRow.WarehouseId);
        Assert.Equal(1000m, warehouseRow.Value);
        Assert.Null(preview.JournalNumber);

        // 2) POST — once, with the date the operator chose.
        var posted = await (await admin.PostJsonAsync(
            $"/api/inventory/reports/opening-stock-value?date={today:yyyy-MM-dd}", new { }))
            .ReadAsAsync<OpeningStockValueDto>();
        Assert.True(posted!.Posted);
        Assert.Equal(today, posted.PostedDate);
        Assert.Equal(1000m, posted.PostedValue);
        Assert.False(string.IsNullOrWhiteSpace(posted.JournalNumber));

        using (var scope = host.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<MasterPosDbContext>();
            var entry = await db.JournalEntries
                .Include(e => e.Lines)
                .SingleAsync(e => e.JournalNumber == posted.JournalNumber);

            Assert.Equal(today, entry.EntryDate);
            var stock = Assert.Single(entry.Lines, l => l.DebitAmount > 0m);
            Assert.Equal(1000m, stock.DebitAmount);
            var capital = Assert.Single(entry.Lines, l => l.CreditAmount > 0m);
            Assert.Equal(1000m, capital.CreditAmount);
            Assert.Equal(entry.Lines.Sum(l => l.DebitAmount), entry.Lines.Sum(l => l.CreditAmount));
        }

        // …and the same snapshot is seeded as FIFO layers, so the value just
        // booked into Stock in Hand is actually drawable by the first sale.
        // Σ layers == what the journal debited, from the first moment.
        using (var scope = host.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<MasterPosDbContext>();
            var layers = await db.StockValueLayers.Where(l => l.ProductId == product.Id).ToListAsync();
            var layer = Assert.Single(layers);
            Assert.Equal(10m, layer.QuantityRemaining);
            Assert.Equal(100m, layer.UnitCost);
            Assert.Equal(posted.PostedValue ?? 0m, layers.Sum(l => l.QuantityRemaining * l.UnitCost));
        }

        // 3) REFUSED — a second posting, for any reason, is a 400.
        var second = await admin.PostJsonAsync(
            $"/api/inventory/reports/opening-stock-value?date={today:yyyy-MM-dd}", new { });
        Assert.Equal(HttpStatusCode.BadRequest, second.StatusCode);

        using (var scope = host.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<MasterPosDbContext>();
            var markerCount = await db.JournalEntries.CountAsync(e => e.SourceDocumentNumber == OpeningStockValueService.Marker);
            Assert.Equal(1, markerCount);
        }

        // 4) SNAPSHOT — more stock arrives afterwards. The live preview grows,
        //    the posted figure must not move: it lives in the journal's lines.
        var later = await CreateProductOrFailAsync(admin, unit.Id, warehouse.Id, group.Id, "Opening Value Later Item", 40m);
        await admin.PostJsonAsync("/api/inventory/opening-stock", new CreateOpeningStockRequest(
            warehouse.Id, today, null, null, [new CreateOpeningStockLineRequest(later.Id, 5, 40)]));

        var after = await admin.GetJsonAsync<OpeningStockValueDto>(
            $"/api/inventory/reports/opening-stock-value?date={today:yyyy-MM-dd}");
        Assert.NotNull(after);
        Assert.True(after!.Posted);
        Assert.Equal(1200m, after.TotalValue);   // live stock moved to 1000 + 200
        Assert.Equal(1000m, after.PostedValue);  // the cutover figure did not
        Assert.Equal(today, after.PostedDate);
        Assert.Equal(posted.JournalNumber, after.JournalNumber);
    }

    /// <summary>Same product creation the shared helper does, but it reports
    /// the server's rejection text instead of a bare 400 — a fresh host has
    /// its own validation context and a silent failure would be undebuggable.</summary>
    private static async Task<ProductDto> CreateProductOrFailAsync(
        HttpClient client, Guid unitId, Guid warehouseId, Guid groupId, string name, decimal purchasePrice)
    {
        var response = await client.PostJsonAsync("/api/masters/products", new UpsertProductRequest(
            Name: ApiTestFixture.Unique(name),
            ItemCode: ApiTestFixture.Unique("I"),
            ProductType: "Inventory",
            CategoryId: null,
            GroupId: groupId,
            UnitId: unitId,
            DefaultWarehouseId: warehouseId,
            Barcode: null,
            PurchasePrice: purchasePrice,
            SalePrice: 150m,
            IsVatApplicable: true,
            ReorderLevel: 0m,
            KotStation: null,
            PrepTimeMinutes: null,
            TrackInPos: true,
            IsActive: true,
            IsRecipe: false,
            UnitConversions: Array.Empty<UpsertProductUnitConversion>()));
        if (response.StatusCode != HttpStatusCode.OK)
            Assert.Fail($"product create returned {(int)response.StatusCode}: {await response.Content.ReadAsStringAsync()}");
        return await response.ReadAsAsync<ProductDto>();
    }

    public void Dispose()
    {
        // Pooling=false on every connection to this database, so this is the
        // only thing holding it open.
        var master = new Microsoft.Data.SqlClient.SqlConnectionStringBuilder(FreshConnectionString())
        {
            InitialCatalog = "master",
        }.ConnectionString;

        using var conn = new Microsoft.Data.SqlClient.SqlConnection(master);
        conn.Open();
        using var cmd = conn.CreateCommand();
        cmd.CommandText =
            $"IF DB_ID(N'{_dbName}') IS NOT NULL " +
            $"BEGIN ALTER DATABASE [{_dbName}] SET SINGLE_USER WITH ROLLBACK IMMEDIATE; " +
            $"DROP DATABASE [{_dbName}]; END";
        try { cmd.ExecuteNonQuery(); }
        catch (Microsoft.Data.SqlClient.SqlException) { /* already gone */ }
    }
}
