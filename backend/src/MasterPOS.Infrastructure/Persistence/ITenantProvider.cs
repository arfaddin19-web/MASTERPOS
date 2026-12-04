namespace MasterPOS.Infrastructure.Persistence;

/// <summary>
/// The company whose rows the current unit of work may see, or <c>null</c>
/// when queries must NOT be scoped at all.
///
/// WHY THIS EXISTS (SAAS-ROADMAP Phase 1): <see cref="MasterPosDbContext"/>
/// installs a global <c>HasQueryFilter</c> on every entity that carries a
/// CompanyId. A filter needs a value, and the value differs per request —
/// but the DbContext lives in Infrastructure, which references only Domain,
/// so it cannot see Application's <c>ICurrentUserContext</c>. This interface
/// is the seam: Infrastructure declares what it needs, the Api layer (the
/// only place that knows about HTTP) supplies it, and every other host
/// (Migrator, design-time factory, tests constructing a context directly)
/// simply passes none and gets an unscoped context.
///
/// <c>null</c> = NO filtering, and that is deliberate for three callers:
///   1. background services (the print drainer and retention sweep have no
///      HTTP context and must see EVERY company's jobs — per-company
///      selection arrives with the Phase 3 print agent);
///   2. the anonymous paths (login must look a user up across companies,
///      setup must see whether ANY company exists, license reads a file);
///   3. schema/migration work, which is not row-scoped at all.
/// </summary>
public interface ITenantProvider
{
    /// <summary>Company to scope queries to, or null to run unscoped.</summary>
    Guid? CompanyId { get; }
}
