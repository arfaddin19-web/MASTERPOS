using MasterPOS.Domain.Common;

namespace MasterPOS.Domain.Auth;

/// <summary>
/// One row per (Role, Feature) — the page-level matrix shown in Settings →
/// Users &amp; Roles. Feature is a page (e.g. Order, Payroll); the UI section
/// it belongs to is derived, not stored. No audit columns — this is a pure
/// permission matrix, not a business document (its own changes are what the
/// Audit Trail logs, not something it self-audits).
/// </summary>
public class RolePermission
{
    public Guid Id { get; set; }

    /// <summary>Owning company (tenant key) — without it a tenant's permission
    /// matrix would be readable by every other tenant. No audit columns on
    /// this entity (see class remarks); this is tenancy, not auditing.</summary>
    public Guid CompanyId { get; set; }

    public Guid RoleId { get; set; }
    public PermissionFeature Feature { get; set; }
    public bool CanView { get; set; }
    public bool CanCreate { get; set; }
    public bool CanEdit { get; set; }
    public bool CanDelete { get; set; }
    public bool CanPrint { get; set; }
    public bool CanApprove { get; set; }

    public Role Role { get; set; } = null!;
}
