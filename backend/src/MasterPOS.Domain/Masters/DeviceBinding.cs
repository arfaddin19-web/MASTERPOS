using MasterPOS.Domain.Common;
using MasterPOS.Domain.Core;

namespace MasterPOS.Domain.Masters;

/// <summary>
/// Locks one physical device (a browser profile on a counter PC, identified by
/// a UUID it mints into localStorage) to exactly one terminal. Terminals used
/// to be a soft per-browser preference, so any machine could bill as any
/// register — two counters could both run as "Counter 1" and Day End's
/// per-terminal reconciliation quietly mixed two drawers. A device registers
/// once (first POS visit picks the register), and every session/bill that
/// device opens is then checked against this binding server-side. One row per
/// device: rebinding updates the existing row rather than stacking history —
/// the audit trail already records who changed what.
/// </summary>
public class DeviceBinding : CompanyOwnedEntity
{
    public Guid BranchId { get; set; }

    /// <summary>The browser-minted device UUID (see frontend lib/device.ts).
    /// Max 64 so a hostile header can't bloat the row.</summary>
    public string DeviceId { get; set; } = null!;

    /// <summary>The terminal this device is locked to — a name from the
    /// Terminals master, not a FK, matching how sessions/bills stamp it.</summary>
    public string TerminalName { get; set; } = null!;

    // ---- Phase 3 print agent (PRINT-AGENT-PROTOCOL §4.1) ----
    // Agent-only heartbeat columns: stamped by the agent's long-poll so a
    // cloud admin can see "agent online, version X" in Settings without a
    // separate agent-state table. POS browser devices never write them
    // (only /api/print/agent/jobs stamps), so NULL = "not an agent / never
    // polled".

    /// <summary>UTC time of the agent's last poll (or NULL for a POS
    /// device). Support signal only — never used for authorization.</summary>
    public DateTime? LastSeenUtc { get; set; }

    /// <summary>Agent build string reported on the poll (max 20).</summary>
    public string? AgentVersion { get; set; }

    public Branch Branch { get; set; } = null!;
}