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
/// The derive-slug path: a FRESH Cloud database shows the first-time setup
/// wizard (there is no company yet, so /api/setup/status says incomplete),
/// and the wizard never sends an org code. Without DeriveSlug that wizard
/// would create a company with a NULL slug — and Cloud login REQUIRES the
/// org field, so the very first tenant on a brand-new Cloud host would be
/// unable to sign in. This test provisions exactly that scenario against
/// its own throwaway database (setup is one-shot per database, so the
/// shared fixture's DB cannot be used) and then logs in with the org code
/// the endpoint derived.
/// </summary>
[Collection(ApiCollection.Name)]
public class CloudSetupSlugTests : IDisposable
{
    private readonly string _dbName;

    public CloudSetupSlugTests()
    {
        _dbName = $"MasterPOSTests_Slug_{Guid.NewGuid():N}";
    }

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

    private static WebApplicationFactory<Program> CreateCloudHost(string connectionString) =>
        new WebApplicationFactory<Program>()
            .WithWebHostBuilder(builder => builder
                .UseSetting("Deployment:Mode", "Cloud")
                .UseSetting("ConnectionStrings:Default", connectionString)
                .UseSetting("License:PublicKey", string.Empty)
                .UseSetting("Logging:EventLog:LogLevel:Default", "None"));

    [Fact]
    public async Task Setup_on_a_fresh_cloud_database_derives_an_org_code_that_can_log_in()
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

        using var host = CreateCloudHost(connectionString);
        var client = host.CreateClient();

        // The wizard's submit, minus the org code — the SPA never sends one.
        var setupResponse = await client.PostJsonAsync("/api/setup", new SetupCompanyRequest(
            CompanyName: "Acme Cloud Cafe",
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
            AdminFullName: "Cloud Owner",
            AdminUsername: "acme-owner",
            AdminPassword: "AcmePass!123",
            AdminEmail: null));
        Assert.Equal(HttpStatusCode.OK, setupResponse.StatusCode);

        var setup = await setupResponse.ReadAsAsync<SetupCompanyResponse>();
        // Derive rule: lowercase, non-alphanumeric runs collapse to one
        // hyphen — what the tenant will type into the org field.
        Assert.Equal("acme-cloud-cafe", setup.Slug);

        // The whole point: the wizard-created tenant can actually get in.
        var login = await client.PostJsonAsync("/api/auth/login", new
        {
            org = setup.Slug,
            username = "acme-owner",
            password = "AcmePass!123",
        });
        Assert.Equal(HttpStatusCode.OK, login.StatusCode);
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
}
