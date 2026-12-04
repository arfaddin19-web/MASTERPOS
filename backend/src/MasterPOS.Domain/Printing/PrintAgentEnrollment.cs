namespace MasterPOS.Domain.Printing;

/// <summary>
/// A one-time enrollment code an Admin mints so a Phase 3 print agent can
/// exchange it for its device-scoped JWT (PRINT-AGENT-PROTOCOL §4.2). The
/// code itself is NEVER stored — only its SHA-256 hash — so a database read
/// cannot recover a live credential. Single-use (<c>ConsumedAtUtc</c>),
/// 24 h expiry, and the row carries the company+branch the agent will be
/// scoped to, so the anonymous exchange needs no other ambient context.
///
/// Plain class (not <c>CompanyOwnedEntity</c>) on purpose, like
/// <c>PendingPrintJob</c>: every row is written with an explicitly stamped
/// CompanyId from the creating admin's claim, and the anonymous enrollment
/// path has no tenant context for the central stamp to fall back to.
/// </summary>
public class PrintAgentEnrollment
{
    public Guid Id { get; set; }

    /// <summary>The company the code provisions an agent for — stamped from
    /// the creating Admin's <c>companyId</c> claim, never from the body.</summary>
    public Guid CompanyId { get; set; }

    /// <summary>Branch the agent will serve. NULL means "resolve at
    /// enrollment": the company's only branch, or a 400 when it has several
    /// (never guess — protocol §4.2).</summary>
    public Guid? BranchId { get; set; }

    /// <summary>Human label the admin gave this agent (becomes the binding's
    /// TerminalName suffix).</summary>
    public string Name { get; set; } = null!;

    /// <summary>Lowercase hex SHA-256 of the plaintext code. Unique index —
    /// also the lookup key at enrollment (one indexed hit, no table scan).</summary>
    public string CodeHash { get; set; } = null!;

    public DateTime CreatedAtUtc { get; set; }

    public DateTime ExpiresAtUtc { get; set; }

    /// <summary>Set when the code is exchanged. A second exchange of the
    /// same code fails the same way an unknown one does (uniform 401).</summary>
    public DateTime? ConsumedAtUtc { get; set; }
}
