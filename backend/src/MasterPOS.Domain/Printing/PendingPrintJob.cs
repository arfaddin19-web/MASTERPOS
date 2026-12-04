namespace MasterPOS.Domain.Printing;

/// <summary>Lifecycle of a persisted slip awaiting delivery to a Windows
/// printer.</summary>
public enum PrintJobStatus
{
    /// <summary>Created and waiting for the background printer worker.</summary>
    Pending = 0,

    /// <summary>Picked up by the worker; a slip in this state when the host
    /// restarts is treated as unfinished and re-queued.</summary>
    Printing = 1,

    /// <summary>Raw bytes handed to the spooler for every copy.</summary>
    Success = 2,

    /// <summary>Every attempt failed (offline printer, spooler error...).
    /// The row is kept as a failure record; the caller can re-print from the
    /// frontend which enqueues a fresh pending job.</summary>
    Failed = 3,

    /// <summary>Leased by a Phase 3 print agent (<c>LeasedBy</c> +
    /// <c>LeasedUntilUtc</c>). The agent path's in-flight state — distinct
    /// from <see cref="Printing"/> (the on-prem drainer's) because exactly one
    /// drain path is active per install (PrintJobs:Mode, see
    /// docs/PRINT-AGENT-PROTOCOL.md §8). A lease past its expiry is reclaimed
    /// by the next agent poll; the on-prem drainer never reads this state.</summary>
    Leased = 4,
}

/// <summary>A print job persisted in the database rather than only in
/// memory, so a power loss or API restart never silently drops slips that
/// were queued but not yet printed. The background worker drains these in
/// order, one printer lane at a time.
///
/// TENANCY (SAAS-ROADMAP Phase 1): this is a ROOT — nothing points at it, so
/// it can never borrow a CompanyId from a parent — which made it the one real
/// cross-tenant leak in the model (TenantAuditTests). It now carries its own
/// CompanyId, stamped at enqueue from the authenticated caller's JWT claim.
/// The drainer and the retention sweep deliberately stay tenant-BLIND: they
/// are background services with no HTTP context (ICurrentUserContext throws
/// outside a request) and must drain every company's jobs on this machine.
/// Per-company selection arrives with the Phase 3 print agent.</summary>
public class PendingPrintJob
{
    public Guid Id { get; set; }

    /// <summary>Owning company, stamped by PrintJobService.EnqueueAsync from
    /// the caller's <c>companyId</c> claim — never settable by the client.</summary>
    public Guid CompanyId { get; set; }

    /// <summary>Owning branch, stamped by PrintJobService.EnqueueAsync in
    /// Phase 3: resolved from the Printers master row whose ConnectionInfo
    /// matches the requested printer name; NULL = branch-agnostic (printer
    /// not in the master) → leaseable by any branch agent of the company
    /// (PRINT-AGENT-PROTOCOL §7). The on-prem drainer ignores it.</summary>
    public Guid? BranchId { get; set; }

    /// <summary>The agent (DeviceBinding.Id) holding the lease while
    /// <see cref="Status"/> == <see cref="PrintJobStatus.Leased"/>.</summary>
    public Guid? LeasedBy { get; set; }

    /// <summary>Lease expiry (UTC). Chosen at lease time to exceed the worst
    /// possible print (5 copies × 15 s write timeout), so a lease never
    /// expires under a holder still legitimately printing; past this time the
    /// row is reclaimable by any agent's next poll.</summary>
    public DateTime? LeasedUntilUtc { get; set; }

    /// <summary>Resolved Windows printer name — validated against the
    /// installed printers before the job is ever persisted.</summary>
    public string Printer { get; set; } = null!;

    /// <summary>Human label shown in the API log / failure records.</summary>
    public string DocName { get; set; } = null!;

    /// <summary>The raw 44-column ESC/POS slip text, one line per row.</summary>
    public string Text { get; set; } = null!;

    /// <summary>Optional payment QR payload (Fonepay dynamic pay URL and the
    /// like) to rasterise onto the slip. Persisted with the job so a queued
    /// slip that survives a restart still prints its QR unchanged.</summary>
    public string? QrPayload { get; set; }

    public int Copies { get; set; } = 1;

    public bool Cut { get; set; } = true;

    public PrintJobStatus Status { get; set; } = PrintJobStatus.Pending;

    /// <summary>How many consecutive attempts failed for this job (and, by
    /// extension, how many for its printer lane).</summary>
    public int ConsecutiveFailures { get; set; }

    public DateTime CreatedAtUtc { get; set; } = DateTime.UtcNow;

    public DateTime? CompletedAtUtc { get; set; }

    public string? LastError { get; set; }
}