using System.Net.Http.Headers;
using System.Text;
using MasterPOS.Application.Auth;
using MasterPOS.Application.Setup;
using MasterPOS.Infrastructure.Persistence;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Storage;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace MasterPOS.Tests.Testing;

/// <summary>
/// One real ASP.NET Core host (via <see cref="WebApplicationFactory{TEntryPoint}"/>)
/// backed by one real SQL Server database, shared across every test class in
/// the assembly via <see cref="ApiCollection"/> — the same "against a real,
/// running system" standard the whole backend was hand-verified against
/// during development, just automated now.
///
/// Setup is one-shot per company (the backend itself enforces that — a
/// second <c>POST /api/setup</c> is rejected), so this fixture runs it
/// exactly once and hands every test the same admin session. Tests that
/// need isolation from each other create their own uniquely-named records
/// (a GUID suffix on names) rather than each getting a private database —
/// that mirrors real usage anyway: one company, many concurrent documents.
/// </summary>
public class ApiTestFixture : IAsyncLifetime
{
    // Public so tests that must log in as THIS install's admin can reuse the
    // exact credentials instead of duplicating the literal (LoginOrgCodeTests
    // needs them to prove two companies can share one username).
    public const string AdminUsername = "test-admin";
    public const string AdminPassword = "TestAdmin@12345!";

    public WebApplicationFactory<Program> Factory { get; private set; } = null!;
    public HttpClient AdminClient { get; private set; } = null!;
    public Guid CompanyId { get; private set; }
    public Guid BranchId { get; private set; }
    public Guid AdminUserId { get; private set; }
    public Guid AdminRoleId { get; private set; }

    /// <summary>Org code (company slug) to send when logging in to the fixture
    /// company: the ensured slug in Cloud mode (login REQUIRES it there —
    /// SAAS-ROADMAP §4.5), null in OnPrem (the resolver ignores the field, so
    /// null keeps the login payload byte-for-byte what it always was).
    /// Read it instead of hardcoding: it is minted once at init and the
    /// slug-mutating tests restore it, so it stays valid for the whole run.</summary>
    public string? FixtureOrg { get; private set; }

    /// <summary>The fixture company's name — stable across every run, used to
    /// find it on an existing database (throwaway companies are named "ZZ ...").</summary>
    private const string FixtureCompanyName = "Automated Test Traders";

    // Public so a test can boot a SECOND host against the SAME database
    // (LoginOrgCodeTests boots a Deployment:Mode=Cloud host — Program.cs reads
    // the env var MASTERPOS_CONNECTION_STRING, NOT the test one, so that host
    // only gets its connection from this value via UseSetting).
    public static string ConnectionString =>
        Environment.GetEnvironmentVariable("MASTERPOS_TEST_CONNECTION_STRING")
        ?? "Server=localhost,14330;Database=MasterPOSTests;User Id=sa;Password=YourStrong!Passw0rd;TrustServerCertificate=True;";

    public async Task InitializeAsync()
    {
        // Tests run against their own throwaway database, never the real
        // MasterPOS install database. Program.cs loads appsettings.Local.json
        // (a per-install file copied into build output with the production
        // connection string) AFTER CreateBuilder's chain — so it out-ranks
        // both appsettings.json and the ConnectionStrings__Default env var.
        // Remove that stale copy from the test output so the override below
        // (env var, which the default chain places after appsettings.json)
        // is what the test host resolves.
        var localAppSettings = Path.Combine(AppContext.BaseDirectory, "appsettings.Local.json");
        try { if (File.Exists(localAppSettings)) File.Delete(localAppSettings); }
        catch (IOException) { /* another host pinned it; ignore and fall through */ }

        // The MASTERPOS_TEST_CONNECTION_STRING env var (double underscore
        // convention) selects the test database; otherwise the fixture's
        // default (localhost,14330 docker SQL Server) is used.
        //
        // License:PublicKey is blanked so the suite never inherits the
        // repo's vendor public key: with a key configured and no matching
        // license.dat next to the test exe, LicenseService.NeedsBlocking()
        // reports a locked site, POST /api/auth/login answers 402 and the
        // fixture can never mint its admin session. An empty key disables
        // enforcement entirely (see LicenseService), which is what an
        // automated suite wants — license behaviour itself is covered by
        // LicensingTests, which drives the validator/service directly.
        //
        // The Windows EventLog provider is switched off: the test host runs
        // non-elevated and cannot create its event source (the Security log
        // is unreadable without elevation), so the very first log write —
        // EF's pre-existing model-validation warning during MigrateAsync —
        // died with ObjectDisposedException and took every test down in
        // fixture init. Tests don't belong in the Windows Application log
        // anyway; console/debug output still flows.
        // Prepare the database BEFORE the host boots: hosted services (the
        // print-queue drainer) query on startup, and a database that doesn't
        // exist yet makes them stop the host — surfacing later as a timing-
        // dependent ObjectDisposedException on the TestServer. A standalone
        // context is enough for schema work; no host services are involved.
        var schemaOptions = new DbContextOptionsBuilder<MasterPosDbContext>()
            .UseSqlServer(ConnectionString)
            .Options;
        using (var schemaDb = new MasterPosDbContext(schemaOptions))
        {
            await EnsureSchemaAsync(schemaDb);
        }

        Factory = new WebApplicationFactory<Program>()
            .WithWebHostBuilder(builder => builder
                .UseSetting("ConnectionStrings:Default", ConnectionString)
                .UseSetting("License:PublicKey", string.Empty)
                .UseSetting("Logging:EventLog:LogLevel:Default", "None"));

        var probeClient = Factory.CreateClient();
        var status = await probeClient.GetJsonAsync<SetupStatusResponse>("/api/setup/status");

        if (status is { IsSetupComplete: false })
        {
            var setupResponse = await probeClient.PostJsonAsync("/api/setup", new SetupCompanyRequest(
                CompanyName: FixtureCompanyName,
                RegisteredName: null,
                // "Cafe" (not "Trading") enables the Dining feature gate —
                // RequireFeature.Dining demands BusinessType == Cafe, which
                // DiningTableAndDiscountOfferTests exercises. SetupAndAuthTests
                // uses the same value; a historical test database was created
                // manually as a Cafe, which masked this mismatch until the
                // baseline path started building fresh databases.
                BusinessType: "Cafe",
                PanNumber: null,
                TaxRegistrationType: "Vat",
                VatRegistrationNumber: "600000000",
                VatRatePercent: 13,
                PayrollEnabled: true,
                TdsEnabled: true,
                BillingEnabled: true,
                BillPrintingEnabled: true,
                BranchName: "Main Branch",
                City: "Kathmandu",
                Address: null,
                Phone: null,
                PaymentModes: null,
                Printers: null,
                AdminFullName: "Test Admin",
                AdminUsername: AdminUsername,
                AdminPassword: AdminPassword,
                AdminEmail: null));
            var setup = await setupResponse.ReadAsAsync<SetupCompanyResponse>();
            CompanyId = setup.CompanyId;
            BranchId = setup.BranchId;
            AdminUserId = setup.AdminUserId;
            AdminRoleId = setup.AdminRoleId;
        }

        // Cloud mode needs the org code BEFORE the first login (it IS the
        // login key, §4.5) — and on an existing database setup has already
        // run, so it cannot come from the setup response. Resolve the fixture
        // company by its stable name and mint a slug with the production
        // derive rule when the database predates slug derivation (a NULL slug
        // makes a company unloggable in Cloud mode at all). OnPrem skips this
        // entirely: FixtureOrg stays null and the login JSON stays byte-for-
        // byte what it always was (the OnPrem resolver ignores the field).
        if (string.Equals(
                Factory.Services.GetRequiredService<IConfiguration>()["Deployment:Mode"],
                "Cloud", StringComparison.OrdinalIgnoreCase))
        {
            using var scope = Factory.Services.CreateScope();
            var db = scope.ServiceProvider.GetRequiredService<MasterPosDbContext>();
            var company = await db.Companies.SingleAsync(c => c.Name == FixtureCompanyName);
            if (string.IsNullOrWhiteSpace(company.Slug))
            {
                company.Slug = DeriveSlug(company.Name);
                await db.SaveChangesAsync();
            }
            FixtureOrg = company.Slug;
        }

        var loginResponse = await probeClient.PostJsonAsync(
            "/api/auth/login", new LoginRequest(AdminUsername, AdminPassword, FixtureOrg));
        var login = await loginResponse.ReadAsAsync<LoginResponse>();

        // Test helpers supply explicit, unique item codes — turn the company's
        // auto-generated item-code mode off so product creation validates the
        // code the tests send (instead of demanding a product group).
        using (var scope = Factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<MasterPosDbContext>();
            var company = await db.Companies.SingleAsync(c => c.Id == login.CompanyId);
            company.AutoGenerateItemCode = false;
            await db.SaveChangesAsync();
        }

        CompanyId = login.CompanyId;
        BranchId = login.DefaultBranchId ?? throw new InvalidOperationException("Setup did not assign a default branch to the admin.");
        AdminUserId = login.UserId;

        AdminClient = Factory.CreateClient();
        AdminClient.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", login.AccessToken);

        // Seed the protected system chart-of-accounts exactly once here so
        // every AccountingTests method sees the same "Cash"/"Bank"/etc. —
        // seeding only succeeds while the chart of accounts is completely
        // empty, so this can't be left to whichever test happens to run
        // first in the shared collection.
        await AdminClient.PostJsonAsync("/api/accounting/chart-of-accounts/seed-defaults", new { });
    }

    /// <summary>
    /// Creates or updates the test database. A FRESH database cannot take
    /// the committed migration chain: the Sept-11 "rebaseline" was never
    /// completed as DDL, so <c>AddFiscalYear</c>'s backfill dies on "Invalid
    /// column name 'OpeningDate'" for any database built from zero —
    /// documented in AGENTS.md and solved for client installs in
    /// MasterPOS.Migrator/Program.cs, whose baseline sequence is mirrored
    /// here so <c>dotnet test</c> works against an empty SQL container with
    /// no manual setup: build the complete schema from the current EF model,
    /// then record every migration id as applied so later runs take the
    /// normal incremental path. An existing database (the common case on a
    /// dev machine) just runs MigrateAsync exactly like a deployed install.
    /// A PARTIALLY migrated database (chain died mid-way) is unrecoverable by
    /// design — drop it and let this baseline rebuild (see AGENTS.md).
    /// </summary>
    /// Public so a test that needs its OWN empty database (e.g. the Cloud
    /// setup-wizard path, which by definition cannot run on a DB that already
    /// has a company) can baseline it exactly like the fixture does.
    public static async Task EnsureSchemaAsync(MasterPosDbContext db)
    {
        var allMigrations = db.Database.GetMigrations().ToList();
        var creator = db.GetService<IRelationalDatabaseCreator>();
        var tableCount = 0;
        if (creator.Exists())
        {
            tableCount = await db.Database.SqlQueryRaw<int>(
                    "SELECT COUNT(*) AS [Value] FROM INFORMATION_SCHEMA.TABLES " +
                    "WHERE TABLE_TYPE = 'BASE TABLE' AND TABLE_NAME <> '__EFMigrationsHistory'")
                .SingleAsync();
        }

        if (tableCount > 0)
        {
            await db.Database.MigrateAsync();
            return;
        }

        // Fresh database — skip the broken historical chain entirely and
        // baseline from the model (identical to MasterPOS.Migrator).
        await db.Database.EnsureCreatedAsync();
        await db.Database.ExecuteSqlRawAsync(
            "IF OBJECT_ID(N'dbo.__EFMigrationsHistory') IS NULL " +
            "BEGIN " +
            "  CREATE TABLE [dbo].[__EFMigrationsHistory] (" +
            "    [MigrationId] nvarchar(150) NOT NULL, " +
            "    [ProductVersion] nvarchar(32) NOT NULL, " +
            "    CONSTRAINT [PK___EFMigrationsHistory] PRIMARY KEY ([MigrationId])); " +
            "END;");

        // Record every migration as applied EXCEPT the ones whose Up() builds
        // schema objects the EF model cannot express (SQL Server triggers) —
        // those must actually run, so they stay pending for the MigrateAsync
        // below. Their SQL is written idempotently for an already-correct
        // schema (IF OBJECT_ID / IF COL_LENGTH guards), so it is safe on a
        // model-built database. Everything else is either model-covered or a
        // historical backfill with nothing to backfill onto a fresh schema.
        var mustRunOnBaseline = new HashSet<string>(StringComparer.Ordinal)
        {
            "20260915060547_AddSalesImmutability",                  // closed-bill immutability triggers
            "20260915150000_RelaxSalesReturnTriggerToAppendOnly",   // + the append-only relax of one of them
        };
        var sql = new StringBuilder(
            "INSERT INTO dbo.__EFMigrationsHistory (MigrationId, ProductVersion) VALUES ");
        sql.AppendJoin(", ",
            allMigrations
                .Where(m => !mustRunOnBaseline.Contains(m))
                .Select(m => $"('{m.Replace("'", "''")}', '8.0.11')"));
        await db.Database.ExecuteSqlRawAsync(sql.ToString());

        // Applies exactly the excluded migrations above (everything else is
        // already recorded); a no-op when nothing is pending.
        await db.Database.MigrateAsync();
    }

    public Task DisposeAsync()
    {
        AdminClient.Dispose();
        Factory.Dispose();
        return Task.CompletedTask;
    }

    /// <summary>A short, collision-proof suffix for test data names — lets
    /// every test create its own "Rice-ab12cd34" instead of colliding with
    /// the same-named row another test (or another run against a reused
    /// database) already left behind.</summary>
    public static string Unique(string prefix) => $"{prefix}-{Guid.NewGuid():N}"[..(prefix.Length + 9)];

    /// <summary>Boots a second host over the SAME database with an EXPLICIT
    /// <c>Deployment:Mode</c>, for tests that pin one specific mode's
    /// contract (e.g. "OnPrem ignores the org field") regardless of which mode
    /// the CI leg's <c>DEPLOYMENT__MODE</c> gave the fixture. UseSetting
    /// outranks that environment variable (pinned by AppInfoModeTests), so the
    /// requested mode is what the host actually runs. Every other setting
    /// mirrors the private Cloud-host helpers in the test files: test DB only
    /// (never the live one), license enforcement off, EventLog off.
    ///
    /// <paramref name="settings"/> are EXTRA key/value pairs applied last, so a
    /// test can boot a host with a config section the production app only
    /// reads at boot (e.g. <c>WebOrders:Enabled</c> — WebOrderOptions is a
    /// singleton resolved from configuration when the host starts, so the
    /// values must be in place BEFORE the first request).</summary>
    public WebApplicationFactory<Program> CreateModeHost(
        string mode,
        string? connectionString = null,
        params (string Key, string Value)[] settings)
    {
        return new WebApplicationFactory<Program>().WithWebHostBuilder(builder =>
        {
            builder.UseSetting("Deployment:Mode", mode)
                .UseSetting("ConnectionStrings:Default", connectionString ?? ConnectionString)
                .UseSetting("License:PublicKey", string.Empty)
                .UseSetting("Logging:EventLog:LogLevel:Default", "None");

            foreach (var (key, value) in settings)
                builder.UseSetting(key, value);
        });
    }

    /// <summary>Mirror of <c>SetupService.DeriveSlug</c>'s production rule so
    /// an existing OnPrem-era database gets the same slug a fresh setup would
    /// have minted (lowercase, runs of non-alphanumerics collapse to one
    /// hyphen, ends trimmed, capped at the column width).</summary>
    private static string DeriveSlug(string companyName)
    {
        var chars = companyName.Trim().ToLowerInvariant()
            .Select(c => char.IsLetterOrDigit(c) && c <= 'z' ? c : '-')
            .ToArray();
        var slug = string.Join("-", new string(chars).Split('-', StringSplitOptions.RemoveEmptyEntries));
        if (slug.Length > 50)
            slug = slug[..50].TrimEnd('-');
        if (slug.Length == 0)
            throw new InvalidOperationException(
                $"Cannot derive an org code from company name '{companyName}'.");
        return slug;
    }
}

[CollectionDefinition(Name)]
public class ApiCollection : ICollectionFixture<ApiTestFixture>
{
    public const string Name = "Api";
}
