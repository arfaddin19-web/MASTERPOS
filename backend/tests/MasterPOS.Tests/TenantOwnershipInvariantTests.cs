using MasterPOS.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata;

namespace MasterPOS.Tests;

/// <summary>
/// The two invariants the entity sweep (SAAS-ROADMAP Phase 1) exists to hold.
///
/// 1. COVERAGE: every mapped table carries a CompanyId — except the tenant
///    roots themselves (Company IS the tenant, it cannot own one). Without
///    this the global query filter silently skips a table, and that table
///    becomes the one place cross-tenant reads survive.
///
/// 2. OWNERSHIP: no row anywhere holds Guid.Empty as its owner. Such a row is
///    invisible to EVERY scoped query — not just other tenants' but its own
///    company's — so an empty owner is data loss, not a placeholder. This is
///    what the migration's backfill establishes for history and what
///    MasterPosDbContext's SaveChanges stamping maintains for new rows; this
///    test is the tripwire that catches either regressing.
///
/// Both are model/database checks rather than behavior probes: they fail the
/// moment the schema drifts, before any business test has to notice.
/// </summary>
public class TenantOwnershipInvariantTests
{
    private static (IReadOnlyList<IEntityType> All, IReadOnlyList<string> MissingCompanyId) InspectModel()
    {
        var options = new DbContextOptionsBuilder<MasterPosDbContext>()
            .UseSqlServer("Server=(invariant);Database=unused;TrustServerCertificate=True")
            .Options;
        using var db = new MasterPosDbContext(options);

        var all = db.Model.GetEntityTypes()
            .Where(e => e.GetTableName() != null)
            .OrderBy(e => e.ClrType.Name, StringComparer.Ordinal)
            .ToList();

        var missing = all
            .Where(e => e.FindProperty("CompanyId") == null)
            .Select(e => e.ClrType.Name)
            .ToList();

        return (all, missing);
    }

    [Fact]
    public void Every_mapped_table_carries_a_CompanyId_except_the_tenant_roots()
    {
        var (all, missing) = InspectModel();

        // Company is the tenant itself; every other table is a tenant-owned
        // row and must be directly filterable — "reachable through a scoped
        /// parent" is NOT good enough, because services do query children as
        // roots (e.g. ReportService reads OrderLines directly).
        var unexpected = missing
            .Where(n => n != nameof(MasterPOS.Domain.Core.Company))
            .ToList();

        Assert.True(unexpected.Count == 0,
            "These tables lack CompanyId, so the global query filter does NOT cover them "
            + "and a direct query on them can read across tenants:\n  "
            + string.Join("\n  ", unexpected));

        // And the model must be non-trivial — a silent model-building failure
        // would make the check above pass vacuously.
        Assert.True(all.Count > 90, $"Expected a full model, saw only {all.Count} entity types.");
    }

    [Fact]
    public async Task No_row_in_any_tenant_table_has_an_empty_owner()
    {
        // Unscoped context on purpose: a tenant-scoped context would HIDE
        // empty-owner rows from itself (the filter can never match Guid.Empty),
        // which is exactly the bug this test exists to catch.
        var options = new DbContextOptionsBuilder<MasterPosDbContext>()
            .UseSqlServer(ConnectionStringForTests())
            .Options;
        using var db = new MasterPosDbContext(options);

        var (all, _) = InspectModel();

        var offenders = new List<string>();
        foreach (var entity in all.Where(e => e.FindProperty("CompanyId") != null))
        {
            // GetSchema() is null for tables mapped without an explicit schema
            // (PrintJobs is b.ToTable("PrintJobs")), which would render as
            // [].[Table] and fail the SQL — default to dbo, SQL Server's own.
            var schema = entity.GetSchema() ?? "dbo";
            var table = $"[{schema}].[{entity.GetTableName()}]";

            // EF1002 (interpolated SQL): the interpolated parts are the schema
            // and table names taken from the EF model above — never user or
            // client input — and they are additionally wrapped in [] here. The
            // count predicate is a constant. No injection surface.
#pragma warning disable EF1002
            var count = await db.Database.SqlQueryRaw<int>(
                    $"SELECT COUNT(*) AS [Value] FROM {table} WHERE CompanyId = '00000000-0000-0000-0000-000000000000'")
                .SingleAsync();
#pragma warning restore EF1002

            if (count > 0)
                offenders.Add($"{entity.ClrType.Name} ({table}): {count} row(s)");
        }

        Assert.True(offenders.Count == 0,
            "Rows with Guid.Empty CompanyId are invisible to every tenant-scoped query — "
            + "their own company cannot see them either. The migration backfill or the "
            + "SaveChanges stamping has regressed:\n  "
            + string.Join("\n  ", offenders));
    }

    private static string ConnectionStringForTests() =>
        Environment.GetEnvironmentVariable("MASTERPOS_TEST_CONNECTION_STRING")
        ?? "Server=localhost,14330;Database=MasterPOSTests;User Id=sa;Password=YourStrong!Passw0rd;TrustServerCertificate=True;";
}
