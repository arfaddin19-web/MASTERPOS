using MasterPOS.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata;

namespace MasterPOS.Tests;

/// <summary>
/// Mechanical tenant-isolation audit over the EF model (SAAS-ROADMAP Phase 0).
///
/// The rule enforced: every table must be reachable ONLY through a path that
/// crosses a <c>CompanyId</c>-carried row. An entity is tenant-safe when either
///
///   (a) it carries its own <c>CompanyId</c> property (Phase 1's global query
///       filter will then scope every query against it), or
///   (b) it has no <c>CompanyId</c> but EVERY parent it can be reached through
///       is itself tenant-safe — the classic child/line row: OrderLine is fine
///       because Order carries CompanyId and a line is only ever reached by
///       going through its order.
///
/// An entity that is neither — a ROOT with no <c>CompanyId</c> — is a leak: a
/// query against it can read every company's rows. That is exactly gap #2 in
/// SAAS-ROADMAP §1.2 (<c>PendingPrintJob</c>, <c>KotPrintLog</c>, …).
///
/// This is a REGRESSION GUARD, not a red bar: today's known gaps are named in
/// <see cref="KnownUnscopedRoots"/> (which doubles as the Phase 1 entity-sweep
/// worklist), so the suite stays green while any NEW unscoped root fails
/// immediately. The allowlist is checked in BOTH directions, so an entity that
/// has since been fixed must be removed from the list — the list cannot rot
/// into a stale excuse.
///
/// Pure model reflection: no SQL, no HTTP, no fixture.
/// </summary>
public class TenantAuditTests
{
    /// <summary>
    /// Entities with no <c>CompanyId</c> and no safe parent path — the known
    /// tenancy gaps this audit flags TODAY. This IS the Phase 1 entity-sweep
    /// worklist (SAAS-ROADMAP §Phase 1, "Entity sweep"): give each one a
    /// CompanyId (or a documented parent-traversal rule), then delete it here.
    ///
    /// Entries are C# CLR type names. Every entry is asserted to STILL be
    /// unscoped, so once fixed it must be removed — that is what keeps this an
    /// honest debt register rather than a stale excuse.
    ///
    /// CLEARED 2026-11-20 (Phase 1): PendingPrintJob was the only real root
    /// and now carries its own CompanyId (migration AddPrintJobCompanyId),
    /// stamped at enqueue by PrintJobService. The list is empty — any entity
    /// landing here fails the build.
    /// </summary>
    private static readonly string[] KnownUnscopedRoots = Array.Empty<string>();

    /// <summary>The tenant root by definition: it IS the tenant row, so it can
    /// never carry a CompanyId pointing at itself.</summary>
    private static readonly string[] TenantRoots = { nameof(MasterPOS.Domain.Core.Company) };

    private static IReadOnlyList<IEntityType> BuildModelEntities()
    {
        // Model building never opens a connection, so a placeholder server name
        // is enough — this audit stays a pure, offline reflection test.
        var options = new DbContextOptionsBuilder<MasterPosDbContext>()
            .UseSqlServer("Server=(tenant-audit);Database=unused;TrustServerCertificate=True")
            .Options;
        using var db = new MasterPosDbContext(options);
        return db.Model.GetEntityTypes()
            .Where(e => e.GetTableName() != null) // mapped tables only
            .OrderBy(e => e.ClrType.Name, StringComparer.Ordinal)
            .ToList();
    }

    private static bool CarriesCompanyId(IEntityType entity) =>
        entity.FindProperty("CompanyId") != null;

    /// <summary>Parent entity types this one can be reached through (FK
    /// principals). Self-referencing FKs are skipped — a row pointing at
    /// another row of its own table provides no tenancy boundary.</summary>
    private static HashSet<IEntityType> Principals(IEntityType entity, IReadOnlyCollection<IEntityType> all) =>
        entity.GetForeignKeys()
            .Select(fk => fk.PrincipalEntityType)
            .Where(p => p != entity && all.Contains(p))
            .ToHashSet();

    /// <summary>Fixpoint over the FK graph: safety flows up from the leaves
    /// (OrderLine becomes safe once Order is), and chains run several levels
    /// deep, so it iterates until nothing changes.</summary>
    private static HashSet<IEntityType> ComputeSafeEntities(IReadOnlyList<IEntityType> entities)
    {
        var safe = entities
            .Where(e => CarriesCompanyId(e) || TenantRoots.Contains(e.ClrType.Name))
            .ToHashSet();

        bool changed;
        do
        {
            changed = false;
            foreach (var entity in entities)
            {
                if (safe.Contains(entity)) continue;
                var principals = Principals(entity, entities);
                if (principals.Count > 0 && principals.All(safe.Contains))
                {
                    safe.Add(entity);
                    changed = true;
                }
            }
        } while (changed);

        return safe;
    }

    [Fact]
    public void Every_table_is_reachable_only_through_a_CompanyId_scoped_path()
    {
        var entities = BuildModelEntities();
        var safe = ComputeSafeEntities(entities);

        var unsafeRoots = entities
            .Where(e => !safe.Contains(e))
            .Where(e => !TenantRoots.Contains(e.ClrType.Name))
            .Select(e => e.ClrType.Name)
            .ToList();

        // Direction 1: nothing NEW may be unscoped. A fresh entity added
        // without a CompanyId and without a safe parent fails here — before it
        // ships, instead of during a security review.
        var unexpected = unsafeRoots.Except(KnownUnscopedRoots).ToList();
        Assert.True(
            unexpected.Count == 0,
            "These entities have no CompanyId and no tenant-scoped parent path — " +
            "a query against them can read every company's rows (SAAS-ROADMAP §1.2 gap #2). " +
            "Either give the entity a CompanyId, or document/implement that it is only " +
            "reachable through a CompanyId-carrying parent.\n  " +
            string.Join("\n  ", unexpected));

        // Direction 2: the allowlist cannot rot. Once an entry has been fixed
        // it must be deleted here, so the list always names real, current gaps
        // (and the Phase 1 worklist can never silently become stale).
        var stale = KnownUnscopedRoots.Except(unsafeRoots).ToList();
        Assert.True(
            stale.Count == 0,
            "These are listed as known unscoped roots but are now tenant-safe — " +
            "remove them from TenantAuditTests.KnownUnscopedRoots:\n  " +
            string.Join("\n  ", stale));
    }
}
