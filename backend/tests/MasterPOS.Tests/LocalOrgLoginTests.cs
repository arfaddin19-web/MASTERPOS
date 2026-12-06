using System.Net;
using System.Net.Http.Json;
using MasterPOS.Application.Setup;
using MasterPOS.Infrastructure.Persistence;
using MasterPOS.Tests.Testing;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace MasterPOS.Tests;

/// <summary>
/// Login unification (docs/PARITY-PLAN.md slice 3, D4): the organisation-code
/// field is drawn on BOTH hosts, so a local install must be able to name its
/// own single company through the same anonymous <c>/api/app-info/version</c>
/// the Cloud form already reads. Two properties:
///
///  1. a one-company install advertises that company — the form pre-fills
///     the org code instead of showing a field that only exists on Cloud;
///  2. it NEVER advertises one when the database holds more than one
///     company. Guessing here would pre-fill a code belonging to a different
///     tenant, and on a shared host that is a wrong-tenant invitation — so
///     the rule is "exactly one", not "the first".
///
/// `org` (the branded-host signal that HIDES the field) stays null in both
/// cases: the two fields mean different things and a local install must not
/// start looking like a branded host — that contract is pinned separately by
/// <c>HostLoginTests.OnPrem_ignores_the_host_entirely</c>.
///
/// Both tests provision their own throwaway database, because the wizard is
/// one-shot per database and the second case needs a SECOND company — the
/// shared fixture's DB is never written to by either.
/// </summary>
[Collection(ApiCollection.Name)]
public class LocalOrgLoginTests : IDisposable
{
    private readonly string _dbName = $"MasterPOSTests_LOrg_{Guid.NewGuid():N}";

    /// <summary>Same server as the fixture, different (fresh) database —
    /// Pooling=false so no pooled connection survives to block the DROP in
    /// Dispose.</summary>
    private string FreshConnectionString()
    {
        var builder = new SqlConnectionStringBuilder(ApiTestFixture.ConnectionString)
        {
            InitialCatalog = _dbName,
            Pooling = false,
        };
        return builder.ConnectionString;
    }

    private static WebApplicationFactory<Program> CreateOnPremHost(string connectionString) =>
        new WebApplicationFactory<Program>()
            .WithWebHostBuilder(builder => builder
                .UseSetting("Deployment:Mode", "OnPrem")
                .UseSetting("ConnectionStrings:Default", connectionString)
                .UseSetting("License:PublicKey", string.Empty)
                .UseSetting("Logging:EventLog:LogLevel:Default", "None"));

    /// <summary>Run the first-time wizard exactly as the SPA submits it (no
    /// slug — the service derives one) and return what the tenant would log
    /// in with.</summary>
    private static async Task<SetupCompanyResponse> ProvisionAsync(HttpClient client, string companyName)
    {
        var response = await client.PostJsonAsync("/api/setup", new SetupCompanyRequest(
            CompanyName: companyName,
            RegisteredName: null,
            BusinessType: "Cafe",
            PanNumber: null,
            TaxRegistrationType: "Vat",
            VatRegistrationNumber: null,
            VatRatePercent: 13,
            PayrollEnabled: true,
            TdsEnabled: true,
            BillingEnabled: true,
            BillPrintingEnabled: true,
            BranchName: "Main Branch",
            City: null,
            Address: null,
            Phone: null,
            PaymentModes: null,
            Printers: null,
            AdminFullName: "Local Owner",
            AdminUsername: "local-owner",
            AdminPassword: "LocalPass!123",
            AdminEmail: null));
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return await response.ReadAsAsync<SetupCompanyResponse>();
    }

    private static async Task<AppInfoDto> AppInfoAsync(WebApplicationFactory<Program> host)
    {
        using var response = await host.CreateClient().GetAsync("/api/app-info/version");
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return await response.ReadAsAsync<AppInfoDto>();
    }

    [Fact]
    public async Task A_one_company_install_advertises_that_company_to_the_login_form()
    {
        var connectionString = FreshConnectionString();

        // Schema BEFORE the host boots (same reason as ApiTestFixture: the
        // print-queue hosted service queries on startup and stops the host
        // against a database that does not exist yet).
        var schemaOptions = new DbContextOptionsBuilder<MasterPosDbContext>()
            .UseSqlServer(connectionString)
            .Options;
        using (var schemaDb = new MasterPosDbContext(schemaOptions))
        {
            await ApiTestFixture.EnsureSchemaAsync(schemaDb);
        }

        using var host = CreateOnPremHost(connectionString);
        var setup = await ProvisionAsync(host.CreateClient(), "Aqsa Kitchen Pvt. Ltd.");

        var info = await AppInfoAsync(host);

        Assert.Equal("OnPrem", info.Mode);
        // THE point of D4: the local form is told what its own org code is.
        Assert.Equal(setup.Slug, info.LocalOrg);
        Assert.Equal("Aqsa Kitchen Pvt. Ltd.", info.LocalOrgName);
        // And it is NOT the branded-host signal — that would HIDE the field.
        Assert.True(string.IsNullOrEmpty(info.Org), "a plain OnPrem host must not advertise a host tenant");
    }

    [Fact]
    public async Task An_install_is_never_guessing_when_more_than_one_company_exists()
    {
        var connectionString = FreshConnectionString();

        var schemaOptions = new DbContextOptionsBuilder<MasterPosDbContext>()
            .UseSqlServer(connectionString)
            .Options;
        using (var schemaDb = new MasterPosDbContext(schemaOptions))
        {
            await ApiTestFixture.EnsureSchemaAsync(schemaDb);
        }

        using var host = CreateOnPremHost(connectionString);
        var client = host.CreateClient();

        var first = await ProvisionAsync(client, "First Local Cafe");
        Assert.Equal("first-local-cafe", first.Slug);

        // Exactly one company so far → advertised (same read, so the second
        // assertion below is a genuine change of state, not a different path).
        var withOne = await AppInfoAsync(host);
        Assert.Equal(first.Slug, withOne.LocalOrg);

        // A second company. Reached through the SERVICE, not the controller:
        // OnboardingController is Cloud-gated on purpose (a second company on
        // an OnPrem install would break AuthService's single-company username
        // lookup), and that gate is what slice 4's checklist guards — the
        // question here is only whether app-info keeps its hands off a guess.
        using (var scope = host.Services.CreateScope())
        {
            var setup = scope.ServiceProvider.GetRequiredService<ISetupService>();
            var second = await setup.OnboardCompanyAsync(new OnboardCompanyRequest(
                CompanyName: "Second Local Cafe",
                Slug: "second-local-cafe",
                BusinessType: "Trading",
                AdminFullName: "Second Owner",
                AdminUsername: "second-owner",
                AdminPassword: "SecondPass!123"));
            Assert.Equal("second-local-cafe", second.Slug);
        }

        var withTwo = await AppInfoAsync(host);
        Assert.True(string.IsNullOrEmpty(withTwo.LocalOrg),
            $"two companies means no safe answer, but app-info returned '{withTwo.LocalOrg}'");
        Assert.True(string.IsNullOrEmpty(withTwo.LocalOrgName),
            $"two companies means no safe answer, but app-info returned '{withTwo.LocalOrgName}'");
    }

    [Fact]
    public async Task A_single_company_whose_row_predates_slug_derivation_still_names_itself()
    {
        // An install set up before 11/21/2026 has Companies.Slug = NULL. The
        // org CODE cannot be shown (there is none, and inventing one would be
        // a lie), but the login line must still say whose workspace this is —
        // otherwise a local login falls back to the generic wording while a
        // branded cloud address says "Signing in to X", and the two screens
        // differ again for a reason that has nothing to do with the mode.
        var connectionString = FreshConnectionString();

        var schemaOptions = new DbContextOptionsBuilder<MasterPosDbContext>()
            .UseSqlServer(connectionString)
            .Options;
        using (var schemaDb = new MasterPosDbContext(schemaOptions))
        {
            await ApiTestFixture.EnsureSchemaAsync(schemaDb);
        }

        using var host = CreateOnPremHost(connectionString);
        var setup = await ProvisionAsync(host.CreateClient(), "Pre Slug Era Cafe");
        Assert.Equal("pre-slug-era-cafe", setup.Slug);

        using (var scope = host.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<MasterPosDbContext>();
            await db.Database.ExecuteSqlRawAsync("UPDATE [Core].[Companies] SET [Slug] = NULL");
        }

        var info = await AppInfoAsync(host);

        Assert.True(string.IsNullOrEmpty(info.LocalOrg),
            $"the slug must stay absent, got '{info.LocalOrg}'");
        Assert.Equal("Pre Slug Era Cafe", info.LocalOrgName);
    }

    public void Dispose()
    {
        // Pooling=false on every connection to this database, so this is the
        // only thing holding it open.
        var master = new SqlConnectionStringBuilder(FreshConnectionString())
        {
            InitialCatalog = "master",
        }.ConnectionString;

        using var conn = new SqlConnection(master);
        conn.Open();
        using var cmd = conn.CreateCommand();
        cmd.CommandText =
            $"IF DB_ID(N'{_dbName}') IS NOT NULL " +
            $"BEGIN ALTER DATABASE [{_dbName}] SET SINGLE_USER WITH ROLLBACK IMMEDIATE; " +
            $"DROP DATABASE [{_dbName}]; END";
        try { cmd.ExecuteNonQuery(); }
        catch (SqlException) { /* already gone (partial init) — nothing to drop */ }
    }

    private sealed record AppInfoDto(string Version, string Mode, string? Org, string? OrgName, string? LocalOrg, string? LocalOrgName);
}
