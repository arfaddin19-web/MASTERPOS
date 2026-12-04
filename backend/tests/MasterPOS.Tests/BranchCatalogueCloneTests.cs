using System.Net;
using System.Net.Http.Headers;
using MasterPOS.Application.Auth;
using MasterPOS.Application.Inventory;
using MasterPOS.Application.Masters;
using MasterPOS.Application.Purchase;
using MasterPOS.Application.Settings;
using MasterPOS.Application.Setup;
using MasterPOS.Infrastructure.Persistence;
using MasterPOS.Tests.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace MasterPOS.Tests;

/// <summary>Clone-on-branch-create (decision 11/29/2026): a second branch
/// arrives with the primary's catalogue -- items, parties and the whole chart
/// of accounts -- plus a warehouse to receive stock into, so it is usable
/// immediately instead of starting as an empty book.
///
/// Runs on its own throwaway database because it creates a full second
/// branch (which the shared fixture would keep), and because the assertion
/// that matters most -- the SAME item code existing in two branches -- only
/// passes with the branch-scoped unique index in place.</summary>
[Collection(ApiCollection.Name)]
public class BranchCatalogueCloneTests : IDisposable
{
    private readonly ApiTestFixture _fixture;
    private readonly string _dbName;
    private readonly string _tag;

    public BranchCatalogueCloneTests(ApiTestFixture fixture)
    {
        _fixture = fixture;
        _tag = Guid.NewGuid().ToString("N")[..8];
        _dbName = $"MasterPOSTests_Branch_{_tag}";
    }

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

    /// <summary>Boots a throwaway shop on this test's own database and returns
    /// (host, authed admin client, primary branch id) -- the scaffolding both
    /// branch tests need.</summary>
    private async Task<(Microsoft.AspNetCore.Mvc.Testing.WebApplicationFactory<Program> Host, HttpClient Admin, Guid PrimaryId)> CreateShopAsync()
    {
        var connectionString = FreshConnectionString();

        var schemaOptions = new DbContextOptionsBuilder<MasterPosDbContext>()
            .UseSqlServer(connectionString)
            .Options;
        using (var schemaDb = new MasterPosDbContext(schemaOptions))
        {
            await ApiTestFixture.EnsureSchemaAsync(schemaDb);
        }

        var host = _fixture.CreateModeHost("OnPrem", connectionString);
        var client = host.CreateClient();

        // A fresh shop (first-run wizard, no org code on OnPrem).
        var username = $"br-{_tag}";
        var setupResponse = await client.PostJsonAsync("/api/setup", new SetupCompanyRequest(
            CompanyName: $"ZZ Branch Shop {_tag}",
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
            AdminFullName: "Branch Owner",
            AdminUsername: username,
            AdminPassword: "BranchPass!123",
            AdminEmail: null));
        Assert.Equal(HttpStatusCode.OK, setupResponse.StatusCode);

        var login = await client.PostJsonAsync("/api/auth/login", new { username, password = "BranchPass!123" });
        Assert.Equal(HttpStatusCode.OK, login.StatusCode);
        var session = await login.ReadAsAsync<LoginResponse>();

        var admin = host.CreateClient();
        admin.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", session.AccessToken);

        Guid primaryId;
        using (var scope = host.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<MasterPosDbContext>();
            primaryId = (await db.Branches.SingleAsync(b => b.Name == "Main Branch")).Id;
        }
        return (host, admin, primaryId);
    }

    [Fact]
    public async Task Creating_a_branch_clones_the_catalogue_warehouse_and_ledger_tree()
    {
        var (host, admin, primaryId) = await CreateShopAsync();
        using (host)
        {

        // Something to clone: one item (with the group the auto-code needs) and one party.
        var unit = await MastersTestHelpers.CreateUnitAsync(admin, "Pc");
        // A fresh company auto-generates item codes from the group, so the
        // group must exist first (the shared helper always sends
        // GroupId: null, hence the direct request here).
        var group = await (await admin.PostJsonAsync("/api/masters/groups",
            new { name = ApiTestFixture.Unique("Branch Group") })).ReadAsAsync<ProductGroupDto>();
        var productResponse = await admin.PostJsonAsync("/api/masters/products", new UpsertProductRequest(
            Name: ApiTestFixture.Unique("Clone Source Item"),
            ItemCode: null,
            ProductType: "Inventory",
            CategoryId: null,
            GroupId: group!.Id,
            UnitId: unit.Id,
            DefaultWarehouseId: null,
            Barcode: null,
            PurchasePrice: 100m,
            SalePrice: 150m,
            IsVatApplicable: true,
            ReorderLevel: 0m,
            KotStation: null,
            PrepTimeMinutes: null,
            TrackInPos: true,
            IsActive: true,
            IsRecipe: false,
            UnitConversions: Array.Empty<UpsertProductUnitConversion>()));
        Assert.Equal(HttpStatusCode.OK, productResponse.StatusCode);
        var product = await productResponse.ReadAsAsync<ProductDto>();
        var party = await MastersTestHelpers.CreatePartyAsync(admin, "Supplier", "Clone Source Supplier");

        // The source product must actually belong to the primary branch --
        // if it were left shared (NULL) the clone would have nothing to copy
        // and the count assertions below would pass vacuously at 0 == 0.
        using (var scope = host.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<MasterPosDbContext>();
            var row = await db.Products.SingleAsync(p => p.Id == product.Id);
            row.BranchId = primaryId;
            await db.SaveChangesAsync();
        }

        var created = await (await admin.PostJsonAsync("/api/settings/branches",
            new CreateBranchRequest("Second Counter", null, null, null, true)))
            .ReadAsAsync<BranchDto>();
        Assert.NotNull(created);
        Assert.False(created!.IsPrimary);

        using (var scope = host.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<MasterPosDbContext>();

            // A warehouse to receive stock into, named after the branch.
            var warehouse = await db.Warehouses.SingleAsync(w => w.BranchId == created.Id);
            Assert.Equal(created.Name, warehouse.Name);

            // Items: cloned, re-pointed at the NEW branch's warehouse, and the
            // SAME item code -- which the old company-wide unique index would
            // have rejected, so this also proves the index was re-scoped.
            var sourceProducts = await db.Products
                .Where(p => p.BranchId == primaryId && !p.IsDeleted)
                .ToListAsync();
            var clonedProducts = await db.Products
                .Where(p => p.BranchId == created.Id && !p.IsDeleted)
                .ToListAsync();
            Assert.Equal(sourceProducts.Count, clonedProducts.Count);
            var clonedItem = Assert.Single(clonedProducts, p => p.Name == product.Name);
            Assert.Equal(product.ItemCode, clonedItem.ItemCode);
            Assert.Equal(warehouse.Id, clonedItem.DefaultWarehouseId);

            // Parties: cloned, but no opening balance and no points travel --
            // a new branch starts owing nothing.
            var clonedParty = await db.Parties.SingleAsync(p => p.BranchId == created.Id && p.Name == party.Name);
            Assert.Equal(0m, clonedParty.OpeningBalanceAmount);
            Assert.Equal(0m, clonedParty.LoyaltyPoints);

            // Chart of accounts: same size, and the tree survived (Cash still
            // hangs off Current Assets -- a flat list would be a silent bug).
            var sourceAccounts = await db.ChartOfAccounts
                .Where(a => a.BranchId == primaryId && !a.IsDeleted)
                .CountAsync();
            var clonedAccounts = await db.ChartOfAccounts
                .Where(a => a.BranchId == created.Id && !a.IsDeleted)
                .ToListAsync();
            Assert.Equal(sourceAccounts, clonedAccounts.Count);
            var cash = Assert.Single(clonedAccounts, a => a.Name == "Cash");
            Assert.NotNull(cash.ParentAccountId);
            Assert.Equal("Current Assets",
                clonedAccounts.Single(a => a.Id == cash.ParentAccountId).Name);

            // THE WHOLE TREE must survive, not just Cash: every non-root clone
            // has a parent that is itself a clone in this branch. A depth-sort
            // regression would flatten level-2 groups (their children come back
            // parentless), which this count-per-level check catches even when
            // "Cash" happens to land right.
            var byId = clonedAccounts.ToDictionary(a => a.Id);
            var orphans = clonedAccounts
                .Where(a => a.ParentAccountId is { } p && !byId.ContainsKey(p))
                .Select(a => a.Name)
                .ToList();
            Assert.True(orphans.Count == 0, $"cloned ledgers with a missing parent: {string.Join(", ", orphans)}");

            var sourceById = await db.ChartOfAccounts
                .Where(a => a.BranchId == primaryId && !a.IsDeleted)
                .ToDictionaryAsync(a => a.Id);
            var sourceByName = sourceById.Values.ToDictionary(a => a.Name);
            // Rebuild the clone's tree and compare it to the source's: for
            // every source account with a parent, the clone's parent must be
            // the clone OF that parent (same name). Catches any link that was
            // silently dropped rather than left orphaned.
            var lostLinks = new List<string>();
            foreach (var clone in clonedAccounts)
            {
                if (!sourceByName.TryGetValue(clone.Name, out var source)) continue; // not a straight copy
                if (source.ParentAccountId is not { } srcParent) continue;
                if (clone.ParentAccountId is not { } cloneParent
                    || !byId.TryGetValue(cloneParent, out var cloneParentRow)
                    || cloneParentRow.Name != sourceById[srcParent].Name)
                    lostLinks.Add(source.Name);
            }
            Assert.True(lostLinks.Count == 0, $"parent links lost while cloning: {string.Join(", ", lostLinks)}");

            // The source branch is untouched.
            Assert.Equal(sourceAccounts,
                await db.ChartOfAccounts.CountAsync(a => a.BranchId == primaryId && !a.IsDeleted));
        }
        }
    }

    /// <summary>THE point of "branch = mini-company": a journal posted in one
    /// branch must not appear in the other branch's Trial Balance or P&amp;L,
    /// even though both branches were given a CLONE of the same chart. The
    /// clone shares names, not ids -- so isolation comes from the accounts
    /// themselves being branch-owned, which is exactly what this pins.</summary>
    [Fact]
    public async Task Trial_balance_and_profit_and_loss_are_per_branch()
    {
        var (host, admin, primaryId) = await CreateShopAsync();
        using (host)
        {
            var today = DateOnly.FromDateTime(DateTime.UtcNow);

            // A journal in the PRIMARY branch: Dr Cash 5000 / Cr Capital Account.
            var cash = await GetAccountAsync(admin, "Cash");
            var capital = await GetAccountAsync(admin, "Capital Account");
            var entry = await (await admin.PostJsonAsync("/api/accounting/journal-entries",
                new MasterPOS.Application.Accounting.CreateJournalEntryRequest(today, "Branch A opening")))
                .ReadAsAsync<MasterPOS.Application.Accounting.JournalEntryDto>();
            await admin.PostJsonAsync($"/api/accounting/journal-entries/{entry.Id}/lines",
                new MasterPOS.Application.Accounting.AddJournalEntryLineRequest(cash.Id, 5000m, 0m, null));
            await admin.PostJsonAsync($"/api/accounting/journal-entries/{entry.Id}/lines",
                new MasterPOS.Application.Accounting.AddJournalEntryLineRequest(capital.Id, 0m, 5000m, null));
            var posted = await (await admin.PostJsonAsync($"/api/accounting/journal-entries/{entry.Id}/post", new {}))
                .ReadAsAsync<MasterPOS.Application.Accounting.JournalEntryDto>();
            Assert.Equal("Posted", posted.Status);

            // Second branch (clones the chart).
            var second = await (await admin.PostJsonAsync("/api/settings/branches",
                new CreateBranchRequest("Ledger Branch", null, null, null, true)))
                .ReadAsAsync<BranchDto>();
            Assert.NotNull(second);

            // Read the reports AS EACH BRANCH via the switcher's header.
            var auth = admin.DefaultRequestHeaders.Authorization;
            var asPrimary = WithBranch(host, auth, primaryId);
            var asSecond = WithBranch(host, auth, second!.Id);

            var tbPrimary = await asPrimary.GetJsonAsync<MasterPOS.Application.Reports.TrialBalanceDto>(
                $"/api/reports/trial-balance?asOfDate={today:yyyy-MM-dd}");
            var tbSecond = await asSecond.GetJsonAsync<MasterPOS.Application.Reports.TrialBalanceDto>(
                $"/api/reports/trial-balance?asOfDate={today:yyyy-MM-dd}");

            Assert.Equal(5000m, tbPrimary!.Rows.SingleOrDefault(r => r.AccountName == "Cash")?.Debit ?? 0m);
            // The clone's Cash has NO balance -- the entry belongs to branch A.
            Assert.Equal(0m, tbSecond!.Rows.SingleOrDefault(r => r.AccountName == "Cash")?.Debit ?? 0m);
            Assert.DoesNotContain(tbSecond.Rows, r => r.Debit == 5000m || r.Credit == 5000m);
            Assert.Equal(5000m, tbPrimary.TotalDebit);
            Assert.Equal(0m, tbSecond.TotalDebit);

            // P&L: an income journal in branch A must not leak into branch B.
            var sales = await GetAccountAsync(admin, "Sales Revenue");
            var sale = await (await admin.PostJsonAsync("/api/accounting/journal-entries",
                new MasterPOS.Application.Accounting.CreateJournalEntryRequest(today, "Branch A sale")))
                .ReadAsAsync<MasterPOS.Application.Accounting.JournalEntryDto>();
            await admin.PostJsonAsync($"/api/accounting/journal-entries/{sale.Id}/lines",
                new MasterPOS.Application.Accounting.AddJournalEntryLineRequest(cash.Id, 1200m, 0m, null));
            await admin.PostJsonAsync($"/api/accounting/journal-entries/{sale.Id}/lines",
                new MasterPOS.Application.Accounting.AddJournalEntryLineRequest(sales.Id, 0m, 1200m, null));
            await admin.PostJsonAsync($"/api/accounting/journal-entries/{sale.Id}/post", new {});

            var window = $"fromDate={today:yyyy-MM-dd}&toDate={today:yyyy-MM-dd}";
            var pnlPrimary = await asPrimary.GetJsonAsync<MasterPOS.Application.Reports.ProfitLossDto>(
                $"/api/reports/profit-loss?{window}");
            var pnlSecond = await asSecond.GetJsonAsync<MasterPOS.Application.Reports.ProfitLossDto>(
                $"/api/reports/profit-loss?{window}");

            Assert.Equal(1200m, pnlPrimary!.TotalIncome);
            Assert.Equal(0m, pnlSecond!.TotalIncome);
            Assert.DoesNotContain(pnlSecond.IncomeLines, l => l.Amount == 1200m);
        }
    }

    /// <summary>The "I created it empty / unticked the box by mistake" remedy:
    /// filling an existing branch copies the primary's catalogue, and pressing
    /// it AGAIN changes nothing -- the skip-existing path is what keeps it from
    /// duplicating rows or tripping the branch-scoped unique indexes.</summary>
    [Fact]
    public async Task Filling_an_empty_branch_is_idempotent()
    {
        var (host, admin, primaryId) = await CreateShopAsync();
        using (host)
        {
            var unit = await MastersTestHelpers.CreateUnitAsync(admin, "Pc");
            var group = await (await admin.PostJsonAsync("/api/masters/groups",
                new { name = ApiTestFixture.Unique("Fill Group") })).ReadAsAsync<ProductGroupDto>();
            await admin.PostJsonAsync("/api/masters/products", new UpsertProductRequest(
                Name: ApiTestFixture.Unique("Fill Source Item"), ItemCode: null, ProductType: "Inventory",
                CategoryId: null, GroupId: group!.Id, UnitId: unit.Id, DefaultWarehouseId: null,
                Barcode: null, PurchasePrice: 100m, SalePrice: 150m, IsVatApplicable: true,
                ReorderLevel: 0m, KotStation: null, PrepTimeMinutes: null, TrackInPos: true,
                IsActive: true, IsRecipe: false, UnitConversions: Array.Empty<UpsertProductUnitConversion>()));
            await MastersTestHelpers.CreatePartyAsync(admin, "Supplier", "Fill Source Supplier");

            // Created EMPTY -- the exact state the fill action exists to repair.
            var empty = await (await admin.PostJsonAsync("/api/settings/branches",
                new CreateBranchRequest("Empty Branch", null, null, null, false)))
                .ReadAsAsync<BranchDto>();
            Assert.NotNull(empty);

            var first = await (await admin.PostJsonAsync(
                $"/api/settings/branches/{empty!.Id}/fill-catalogue", new { })).ReadAsAsync<Dictionary<string, string>>();
            Assert.Contains("items", first["message"], StringComparison.Ordinal);

            var (after1, parties1, accounts1) = await CountAsync(host, empty.Id);
            Assert.True(after1 > 0, "fill copied no items into the empty branch");
            Assert.True(parties1 > 0, "fill copied no parties");
            Assert.True(accounts1 > 0, "fill copied no ledgers");

            // Press it AGAIN: same numbers, no 4xx/5xx from a duplicate key.
            var again = await admin.PostJsonAsync($"/api/settings/branches/{empty.Id}/fill-catalogue", new {});
            Assert.Equal(HttpStatusCode.OK, again.StatusCode);

            var (after2, parties2, accounts2) = await CountAsync(host, empty.Id);
            Assert.Equal(after1, after2);
            Assert.Equal(parties1, parties2);
            Assert.Equal(accounts1, accounts2);

            // THE REAL UI FLOW: the hint appears when you are looking AT the
            // empty branch, so the fill runs with that branch active -- which
            // makes the SOURCE (primary) a different branch from the active
            // one. Without IgnoreQueryFilters the source reads are hidden by
            // the branch filter and the fill copies nothing at all.
            var sparse = await (await admin.PostJsonAsync("/api/settings/branches",
                new CreateBranchRequest("Sparse Branch", null, null, null, false)))
                .ReadAsAsync<BranchDto>();
            var asSparse = WithBranch(host, admin.DefaultRequestHeaders.Authorization, sparse!.Id);
            var fillSparse = await asSparse.PostJsonAsync(
                $"/api/settings/branches/{sparse.Id}/fill-catalogue", new {});
            Assert.Equal(HttpStatusCode.OK, fillSparse.StatusCode);

            var (sparseProducts, sparseParties, sparseAccounts) = await CountAsync(host, sparse.Id);
            Assert.True(sparseProducts > 0, "fill copied no items while the target branch was active");
            Assert.True(sparseParties > 0, "fill copied no parties while the target branch was active");
            Assert.True(sparseAccounts > 0, "fill copied no ledgers while the target branch was active");

            // The source is still intact and the primary is refused outright.
            var primaryFill = await admin.PostJsonAsync($"/api/settings/branches/{primaryId}/fill-catalogue", new {});
            Assert.Equal(HttpStatusCode.BadRequest, primaryFill.StatusCode);
        }
    }

    private static async Task<(int Products, int Parties, int Accounts)> CountAsync(
        Microsoft.AspNetCore.Mvc.Testing.WebApplicationFactory<Program> host, Guid branchId)
    {
        using var scope = host.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<MasterPosDbContext>();
        return (
            await db.Products.CountAsync(p => p.BranchId == branchId && !p.IsDeleted),
            await db.Parties.CountAsync(p => p.BranchId == branchId && !p.IsDeleted),
            await db.ChartOfAccounts.CountAsync(a => a.BranchId == branchId && !a.IsDeleted));
    }

    /// <summary>The four voucher LISTINGS plus the Balance Sheet must follow the
    /// switcher the way TB/P&amp;L do. These are the reads that enumerate
    /// journals directly (rather than keying off branch-owned account ids),
    /// which is exactly why they needed the explicit
    /// <see cref="JournalEntryScope"/> -- and why the naive "just add
    /// JournalEntry to the global branch filter" fix would have broken
    /// company-wide JV numbering.</summary>
    [Fact]
    public async Task Voucher_listings_and_balance_sheet_are_per_branch()
    {
        var (host, admin, primaryId) = await CreateShopAsync();
        using (host)
        {
            var today = DateOnly.FromDateTime(DateTime.UtcNow);
            var window = $"fromDate={today:yyyy-MM-dd}&toDate={today:yyyy-MM-dd}";

            var cash = await GetAccountAsync(admin, "Cash");
            var capital = await GetAccountAsync(admin, "Capital Account");

            // One posted voucher in the PRIMARY branch.
            var entry = await (await admin.PostJsonAsync("/api/accounting/journal-entries",
                new MasterPOS.Application.Accounting.CreateJournalEntryRequest(today, "Primary only")))
                .ReadAsAsync<MasterPOS.Application.Accounting.JournalEntryDto>();
            await admin.PostJsonAsync($"/api/accounting/journal-entries/{entry.Id}/lines",
                new MasterPOS.Application.Accounting.AddJournalEntryLineRequest(cash.Id, 2500m, 0m, null));
            await admin.PostJsonAsync($"/api/accounting/journal-entries/{entry.Id}/lines",
                new MasterPOS.Application.Accounting.AddJournalEntryLineRequest(capital.Id, 0m, 2500m, null));
            var posted = await (await admin.PostJsonAsync($"/api/accounting/journal-entries/{entry.Id}/post", new {}))
                .ReadAsAsync<MasterPOS.Application.Accounting.JournalEntryDto>();
            Assert.Equal("Posted", posted.Status);

            var second = await (await admin.PostJsonAsync("/api/settings/branches",
                new CreateBranchRequest("Listing Branch", null, null, null, true)))
                .ReadAsAsync<BranchDto>();
            Assert.NotNull(second);

            var auth = admin.DefaultRequestHeaders.Authorization;
            var asPrimary = WithBranch(host, auth, primaryId);
            var asSecond = WithBranch(host, auth, second!.Id);

            // Day Book: one voucher as branch A, none as branch B.
            var dbPrimary = await asPrimary.GetJsonAsync<MasterPOS.Application.Reports.DayBookDto>(
                $"/api/reports/day-book?{window}");
            var dbSecond = await asSecond.GetJsonAsync<MasterPOS.Application.Reports.DayBookDto>(
                $"/api/reports/day-book?{window}");
            Assert.Equal(1, dbPrimary!.EntryCount);
            Assert.Equal(2500m, dbPrimary.TotalDebit);
            Assert.Equal(0, dbSecond!.EntryCount);
            Assert.DoesNotContain(dbSecond.Rows, r => r.Debit == 2500m);

            // Journal Register (line level): same split.
            var jrPrimary = await asPrimary.GetJsonAsync<MasterPOS.Application.Reports.JournalRegisterDto>(
                $"/api/reports/journal-register?{window}");
            var jrSecond = await asSecond.GetJsonAsync<MasterPOS.Application.Reports.JournalRegisterDto>(
                $"/api/reports/journal-register?{window}");
            Assert.Equal(2, jrPrimary!.EntryCount);   // two lines in one voucher
            Assert.Equal(2500m, jrPrimary.TotalDebit);
            Assert.Equal(0, jrSecond!.EntryCount);

            // The JV list itself (used by the Journal Voucher screen).
            var jvPrimary = await asPrimary.GetJsonAsync<List<MasterPOS.Application.Accounting.JournalEntryDto>>(
                "/api/accounting/journal-entries");
            var jvSecond = await asSecond.GetJsonAsync<List<MasterPOS.Application.Accounting.JournalEntryDto>>(
                "/api/accounting/journal-entries");
            Assert.Contains(jvPrimary!, j => j.Id == entry.Id && j.Status == "Posted");
            Assert.DoesNotContain(jvSecond!, j => j.Id == entry.Id);

            // Contra list (a voucher listing in its own right). No contras were
            // posted, so both must come back empty rather than leaking one.
            var contraPrimary = await asPrimary.GetJsonAsync<List<MasterPOS.Application.Accounting.ContraDto>>(
                "/api/accounting/contras");
            var contraSecond = await asSecond.GetJsonAsync<List<MasterPOS.Application.Accounting.ContraDto>>(
                "/api/accounting/contras");
            Assert.NotNull(contraPrimary);
            Assert.NotNull(contraSecond);
            Assert.Empty(contraPrimary!);
            Assert.Empty(contraSecond!);

            // Balance Sheet carries the voucher's asset only in branch A.
            var bsPrimary = await asPrimary.GetJsonAsync<MasterPOS.Application.Reports.BalanceSheetDto>(
                $"/api/reports/balance-sheet?asOfDate={today:yyyy-MM-dd}");
            var bsSecond = await asSecond.GetJsonAsync<MasterPOS.Application.Reports.BalanceSheetDto>(
                $"/api/reports/balance-sheet?asOfDate={today:yyyy-MM-dd}");
            Assert.Equal(2500m, bsPrimary!.TotalAssets);
            Assert.Equal(0m, bsSecond!.TotalAssets);
            Assert.DoesNotContain(bsSecond.AssetLines, l => l.Amount == 2500m);

            // Voucher NUMBERS stay company-wide: the JV- sequence is scanned
            // across the whole company, so BOTH branches preview the same next
            // number. This is the regression guard for the trap -- if anyone
            // later puts JournalEntry into the DbContext's branch-scoped set,
            // branch B's scan becomes branch-local, it sees no JV- rows and
            // returns JV-001, which then COLLIDES on the unique
            // IX_JournalEntries_CompanyId_JournalNumber index when branch A
            // posts its own JV-001. Equal numbers = the scan is still global.
            var nextPrimary = await asPrimary.GetJsonAsync<MasterPOS.Application.Accounting.NextJournalNumberDto>(
                "/api/accounting/journal-entries/next-number");
            var nextSecond = await asSecond.GetJsonAsync<MasterPOS.Application.Accounting.NextJournalNumberDto>(
                "/api/accounting/journal-entries/next-number");
            Assert.NotNull(nextPrimary);
            Assert.NotNull(nextSecond);
            Assert.NotEqual(string.Empty, nextPrimary!.JournalNumber);
            Assert.Equal(nextPrimary.JournalNumber, nextSecond!.JournalNumber);
        }
    }

    /// <summary>The five DOCUMENT lists (purchase invoices/returns, stock
    /// adjustments/transfers/settlements) must follow the switcher. These are
    /// the last "everything shows the same" gap: each table carries a
    /// company-wide unique document number, so they are scoped at the call
    /// site via <see cref="DocumentScope"/> rather than by a global filter
    /// (which would corrupt the counter heal-scans and the party/warehouse
    /// delete guards that legitimately need to see every branch).</summary>
    [Fact]
    public async Task Document_lists_are_per_branch()
    {
        var (host, admin, primaryId) = await CreateShopAsync();
        using (host)
        {
            var today = DateOnly.FromDateTime(DateTime.UtcNow);

            // Everything a document needs, all in the PRIMARY branch.
            var unit = await MastersTestHelpers.CreateUnitAsync(admin, "Pc");
            var warehouse = await MastersTestHelpers.CreateWarehouseAsync(admin, primaryId, "Doc List WH");
            var supplier = await MastersTestHelpers.CreatePartyAsync(admin, "Supplier", "Doc List Supplier");
            var group = await (await admin.PostJsonAsync("/api/masters/groups",
                new { name = ApiTestFixture.Unique("Doc Group") })).ReadAsAsync<ProductGroupDto>();
            var productResp = await admin.PostJsonAsync("/api/masters/products", new UpsertProductRequest(
                Name: ApiTestFixture.Unique("Doc List Item"), ItemCode: null, ProductType: "Inventory",
                CategoryId: null, GroupId: group!.Id, UnitId: unit.Id, DefaultWarehouseId: warehouse.Id,
                Barcode: null, PurchasePrice: 100m, SalePrice: 150m, IsVatApplicable: true,
                ReorderLevel: 0m, KotStation: null, PrepTimeMinutes: null, TrackInPos: true,
                IsActive: true, IsRecipe: false, UnitConversions: Array.Empty<UpsertProductUnitConversion>()));
            if (!productResp.IsSuccessStatusCode)
                throw new InvalidOperationException($"product create {(int)productResp.StatusCode}: {await productResp.Content.ReadAsStringAsync()}");
            var product = await productResp.ReadAsAsync<ProductDto>();
            await admin.PostJsonAsync("/api/inventory/opening-stock", new CreateOpeningStockRequest(
                warehouse.Id, today, null, null,
                [new CreateOpeningStockLineRequest(product.Id, 50, 100)]));

            // 1. Purchase invoice.
            var invoice = await (await admin.PostJsonAsync("/api/purchase/invoices", new CreatePurchaseInvoiceRequest(
                supplier.Id, null, today, null, null))).ReadAsAsync<PurchaseInvoiceDto>();
            await admin.PostJsonAsync($"/api/purchase/invoices/{invoice.Id}/lines",
                new AddPurchaseInvoiceLineRequest(product.Id, unit.Id, 10, 100, 0, 0));
            await admin.PostJsonAsync($"/api/purchase/invoices/{invoice.Id}/post", new { });

            // 2. Purchase return against it.
            var ret = await (await admin.PostJsonAsync("/api/purchase/returns", new CreatePurchaseReturnRequest(
                supplier.Id, invoice.Id, today, null, "Vat", "Rate", null, null)))
                .ReadAsAsync<PurchaseReturnDto>();
            await admin.PostJsonAsync($"/api/purchase/returns/{ret.Id}/lines",
                new AddPurchaseReturnLineRequest(product.Id, unit.Id, 1, 100, 0));
            await admin.PostJsonAsync($"/api/purchase/returns/{ret.Id}/post", new { });

            // 3. Stock adjustment (draft is enough -- the list shows all statuses).
            var adjustment = await (await admin.PostJsonAsync("/api/inventory/adjustments",
                new CreateStockAdjustmentRequest(warehouse.Id, today, null, null,
                    [new CreateStockAdjustmentLineRequest(product.Id, 45)])))
                .ReadAsAsync<StockAdjustmentDto>();
            Assert.False(string.IsNullOrWhiteSpace(adjustment.AdjustmentNumber));

            // 4. Stock transfer between two warehouses of the same branch.
            var warehouse2 = await MastersTestHelpers.CreateWarehouseAsync(admin, primaryId, "Doc List WH2");
            var transfer = await (await admin.PostJsonAsync("/api/inventory/transfers",
                new CreateStockTransferRequest(warehouse.Id, warehouse2.Id, today, null, null)))
                .ReadAsAsync<StockTransferDto>();
            await admin.PostJsonAsync($"/api/inventory/transfers/{transfer.Id}/lines",
                new AddStockTransferLineRequest(product.Id, unit.Id, 5));

            // 5. Stock settlement.
            var settlement = await (await admin.PostJsonAsync("/api/inventory/settlements",
                new CreateStockSettlementRequest(warehouse.Id, today, null, null, null,
                    [new CreateStockSettlementLineRequest(product.Id, 1)])))
                .ReadAsAsync<StockSettlementDto>();
            Assert.False(string.IsNullOrWhiteSpace(settlement.SettlementNumber));

            var second = await (await admin.PostJsonAsync("/api/settings/branches",
                new CreateBranchRequest("Doc List Branch", null, null, null, true)))
                .ReadAsAsync<BranchDto>();
            Assert.NotNull(second);

            var auth = admin.DefaultRequestHeaders.Authorization;
            var asPrimary = WithBranch(host, auth, primaryId);
            var asSecond = WithBranch(host, auth, second!.Id);

            // Every list must show the documents in their own branch...
            var pInvoices = await asPrimary.GetJsonAsync<List<PurchaseInvoiceDto>>("/api/purchase/invoices");
            var pReturns = await asPrimary.GetJsonAsync<List<PurchaseReturnDto>>("/api/purchase/returns");
            var pAdjust = await asPrimary.GetJsonAsync<List<StockAdjustmentDto>>("/api/inventory/adjustments");
            var pTransfer = await asPrimary.GetJsonAsync<List<StockTransferDto>>("/api/inventory/transfers");
            var pSettle = await asPrimary.GetJsonAsync<List<StockSettlementDto>>("/api/inventory/settlements");

            Assert.Contains(pInvoices!, i => i.Id == invoice.Id);
            Assert.Contains(pReturns!, r => r.Id == ret.Id);
            Assert.Contains(pAdjust!, a => a.Id == adjustment.Id);
            Assert.Contains(pTransfer!, t => t.Id == transfer.Id);
            Assert.Contains(pSettle!, s => s.Id == settlement.Id);

            // ...and none of them may leak into a branch that has no documents
            // of its own. This is the assertion that fails without the scope.
            var sInvoices = await asSecond.GetJsonAsync<List<PurchaseInvoiceDto>>("/api/purchase/invoices");
            var sReturns = await asSecond.GetJsonAsync<List<PurchaseReturnDto>>("/api/purchase/returns");
            var sAdjust = await asSecond.GetJsonAsync<List<StockAdjustmentDto>>("/api/inventory/adjustments");
            var sTransfer = await asSecond.GetJsonAsync<List<StockTransferDto>>("/api/inventory/transfers");
            var sSettle = await asSecond.GetJsonAsync<List<StockSettlementDto>>("/api/inventory/settlements");

            Assert.Empty(sInvoices!);
            Assert.Empty(sReturns!);
            Assert.Empty(sAdjust!);
            Assert.Empty(sTransfer!);
            Assert.Empty(sSettle!);

            // Numbering must stay COMPANY-WIDE: the shared BillSerialCounter
            // carries no BranchId (so it is never branch-filtered) and both
            // branches read that one row, therefore both preview the SAME next
            // serial. Whoever posts first takes it and bumps the counter.
            //
            // This is the mirror image of the voucher trap: if someone made the
            // document TABLES branch-filtered at the DbContext level, branch
            // B's heal-scan (which repairs a drifted counter by scanning the
            // numbers actually on file) would see no invoices and fail to
            // repair -- so a branch whose counter had been reset would reissue
            // a serial another branch already owns. Equal previews = one shared
            // sequence, still intact.
            var nextPrimary = await asPrimary.GetJsonAsync<NextPurchaseInvoiceNumberDto>(
                $"/api/purchase/invoices/next-number?invoiceDate={today:yyyy-MM-dd}");
            var nextSecond = await asSecond.GetJsonAsync<NextPurchaseInvoiceNumberDto>(
                $"/api/purchase/invoices/next-number?invoiceDate={today:yyyy-MM-dd}");
            Assert.NotNull(nextPrimary);
            Assert.NotNull(nextSecond);
            Assert.Equal(nextPrimary!.Serial, nextSecond!.Serial);
        }
    }

    /// <summary>The SALES-side reports must follow the switcher. These were the
    /// last unscoped enumerations: Sales Book, item-wise/ranking, VAT sales
    /// register, sales collection, KOT history/timeline and cancelled KOTs all
    /// read Orders/OrderLines directly. Note several of them reach the branch
    /// through a PARENT navigation (<c>l.Order.BranchId</c>) because
    /// OrderLine/OrderPayment/KotPrintLog carry no BranchId of their own.</summary>
    [Fact]
    public async Task Sales_reports_are_per_branch()
    {
        var (host, admin, primaryId) = await CreateShopAsync();
        using (host)
        {
            var today = DateOnly.FromDateTime(DateTime.UtcNow);
            var window = $"fromDate={today:yyyy-MM-dd}&toDate={today:yyyy-MM-dd}";
            var now = DateTime.UtcNow;

            // One paid bill with one line, seeded straight into the PRIMARY
            // branch (no test drives the full POS flow, so the DbContext is
            // the seam -- the same one PrintAgentTests uses for printers).
            var unit = await MastersTestHelpers.CreateUnitAsync(admin, "Pc");
            var group = await (await admin.PostJsonAsync("/api/masters/groups",
                new { name = ApiTestFixture.Unique("Sales Group") })).ReadAsAsync<ProductGroupDto>();
            var productResp = await admin.PostJsonAsync("/api/masters/products", new UpsertProductRequest(
                Name: ApiTestFixture.Unique("Sales Report Item"), ItemCode: null, ProductType: "Inventory",
                CategoryId: null, GroupId: group!.Id, UnitId: unit.Id, DefaultWarehouseId: null,
                Barcode: null, PurchasePrice: 100m, SalePrice: 150m, IsVatApplicable: true,
                ReorderLevel: 0m, KotStation: null, PrepTimeMinutes: null, TrackInPos: true,
                IsActive: true, IsRecipe: false, UnitConversions: Array.Empty<UpsertProductUnitConversion>()));
            Assert.Equal(HttpStatusCode.OK, productResp.StatusCode);
            var product = await productResp.ReadAsAsync<ProductDto>();

            Guid orderId;
            using (var scope = host.Services.CreateScope())
            {
                var db = scope.ServiceProvider.GetRequiredService<MasterPosDbContext>();
                var companyId = db.Branches.First(b => b.Id == primaryId).CompanyId;
                var cashier = db.Users.First(u => u.CompanyId == companyId);

                var order = new MasterPOS.Domain.Sales.Order
                {
                    Id = Guid.NewGuid(),
                    CompanyId = companyId,
                    BranchId = primaryId,
                    OrderNumber = $"ORD-SALRPT-{_tag}",
                    OrderType = MasterPOS.Domain.Common.OrderType.DineIn,
                    CashierUserId = cashier.Id,
                    Status = MasterPOS.Domain.Common.OrderStatus.Paid,
                    SubTotalAmount = 700m,
                    VatAmount = 91m,
                    GrandTotalAmount = 791m,
                    OpenedAtUtc = now,
                    ClosedAtUtc = now,
                    BillNo = $"SALRPT-{_tag}",
                    BillType = "Vat",
                };
                db.Orders.Add(order);
                db.OrderLines.Add(new MasterPOS.Domain.Sales.OrderLine
                {
                    Id = Guid.NewGuid(),
                    CompanyId = companyId,
                    Order = order,
                    ProductId = product.Id,
                    Quantity = 7,
                    UnitPrice = 100m,
                    LineTotalAmount = 700m,
                });
                await db.SaveChangesAsync();
                orderId = order.Id;
            }

            var second = await (await admin.PostJsonAsync("/api/settings/branches",
                new CreateBranchRequest("Sales Report Branch", null, null, null, true)))
                .ReadAsAsync<BranchDto>();
            Assert.NotNull(second);

            var auth = admin.DefaultRequestHeaders.Authorization;
            var asPrimary = WithBranch(host, auth, primaryId);
            var asSecond = WithBranch(host, auth, second!.Id);

            // Sales Book (Orders root).
            var bookPrimary = await asPrimary.GetJsonAsync<MasterPOS.Application.Reports.SalesBookDto>(
                $"/api/reports/sales-book?{window}");
            var bookSecond = await asSecond.GetJsonAsync<MasterPOS.Application.Reports.SalesBookDto>(
                $"/api/reports/sales-book?{window}");
            Assert.Contains(bookPrimary!.Rows, r => r.OrderId == orderId);
            Assert.DoesNotContain(bookSecond!.Rows, r => r.OrderId == orderId);
            Assert.Equal(0, bookSecond.RowCount);

            // Sales Itemwise (OrderLines root -- reaches branch via Order).
            var itemPrimary = await asPrimary.GetJsonAsync<MasterPOS.Application.Reports.SalesItemwiseDto>(
                $"/api/reports/sales-itemwise?{window}");
            var itemSecond = await asSecond.GetJsonAsync<MasterPOS.Application.Reports.SalesItemwiseDto>(
                $"/api/reports/sales-itemwise?{window}");
            Assert.Equal(700m, itemPrimary!.TotalAmount);
            Assert.Equal(0m, itemSecond!.TotalAmount);

            // Sales Ranking (same OrderLines root, aggregated differently).
            var rankPrimary = await asPrimary.GetJsonAsync<MasterPOS.Application.Reports.SalesRankingDto>(
                $"/api/reports/sales-ranking?{window}");
            var rankSecond = await asSecond.GetJsonAsync<MasterPOS.Application.Reports.SalesRankingDto>(
                $"/api/reports/sales-ranking?{window}");
            Assert.True(rankPrimary!.Rows.Count > 0, "primary ranking should see the bill");
            Assert.Empty(rankSecond!.Rows);

            // Sales Collection (OrderPayment root -- also reaches via Order).
            var collPrimary = await asPrimary.GetJsonAsync<MasterPOS.Application.Reports.SalesCollectionDto>(
                $"/api/reports/sales-collection?{window}");
            var collSecond = await asSecond.GetJsonAsync<MasterPOS.Application.Reports.SalesCollectionDto>(
                $"/api/reports/sales-collection?{window}");
            Assert.NotNull(collPrimary);
            Assert.NotNull(collSecond);
            Assert.Equal(0m, collSecond!.TotalCollected);

            // VAT sales register (Orders root, needs BillNo -- set above).
            var vatPrimary = await asPrimary.GetJsonAsync<MasterPOS.Application.Reports.VatSalesRegisterDto>(
                $"/api/reports/vat-sales-register?{window}");
            var vatSecond = await asSecond.GetJsonAsync<MasterPOS.Application.Reports.VatSalesRegisterDto>(
                $"/api/reports/vat-sales-register?{window}");
            Assert.Contains(vatPrimary!.Rows, r => r.InvoiceNo == $"SALRPT-{_tag}");
            Assert.DoesNotContain(vatSecond!.Rows, r => r.InvoiceNo == $"SALRPT-{_tag}");
        }
    }

    /// <summary>A fresh client that sends the switcher's <c>X-Branch-Id</c>
    /// header, i.e. "read these reports as branch X".</summary>
    private static HttpClient WithBranch(
        Microsoft.AspNetCore.Mvc.Testing.WebApplicationFactory<Program> host,
        System.Net.Http.Headers.AuthenticationHeaderValue? auth,
        Guid branchId)
    {
        var client = host.CreateClient();
        if (auth is not null) client.DefaultRequestHeaders.Authorization = auth;
        client.DefaultRequestHeaders.Add("X-Branch-Id", branchId.ToString());
        return client;
    }

    private static async Task<MasterPOS.Application.Accounting.ChartOfAccountDto> GetAccountAsync(HttpClient client, string name)
    {
        var accounts = await client.GetJsonAsync<List<MasterPOS.Application.Accounting.ChartOfAccountDto>>(
            "/api/accounting/chart-of-accounts");
        return accounts!.Single(a => a.Name == name);
    }

    public void Dispose()
    {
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
