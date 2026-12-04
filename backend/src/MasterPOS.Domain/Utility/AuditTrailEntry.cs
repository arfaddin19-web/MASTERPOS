namespace MasterPOS.Domain.Utility;

/// <summary>
/// The IRD field-level change trail. Written by <c>AuditTrailInterceptor</c>
/// on every entity mutation — the interceptor snapshots old→new values per
/// property before the save goes through, so the database carries a
/// complete, immutable "who, when, what" record of every action and its
/// effect on the data: exactly the "record every action with user ID, date,
/// time, and effect on the database" the Electronic Billing Procedure asks
/// for. Complements (not replaces) the prose <see cref="AuditLogEntry"/>,
/// which records the human-readable business moments.
/// </summary>
public class AuditTrailEntry
{
    public Guid Id { get; set; }
    public Guid CompanyId { get; set; }

    /// <summary>Null when the mutation came from outside a user request
    /// (background jobs), never attributed to a user.</summary>
    public Guid? UserId { get; set; }

    /// <summary>"Sales.Order", "Masters.Product", ... — the CLR type name
    /// with the "MasterPOS.Domain." prefix stripped.</summary>
    public string EntityName { get; set; } = null!;
    public Guid EntityId { get; set; }

    /// <summary>Created | Updated | Deleted</summary>
    public string Action { get; set; } = null!;

    /// <summary>Short human line, e.g. "Changed 3 field(s)".</summary>
    public string Summary { get; set; } = null!;

    /// <summary>JSON array of { property, old, new } for the mutated fields —
    /// no old value for a Create (new-only snapshot).</summary>
    public string PropertyChangesJson { get; set; } = null!;

    public DateTime OccurredAtUtc { get; set; } = DateTime.UtcNow;
}