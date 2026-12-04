namespace MasterPOS.Api.Printing;

/// <summary>
/// Mode-selected print dispatch at the enqueue edge (SAAS-ROADMAP §4.2 rule
/// 2 — mode forks live at the edges, chosen by <c>PrintQueueMode</c> at
/// startup in Program.cs so this fork and the drainer's can never disagree
/// (§4.1's print row; docs/PARITY-PLAN.md D3). The queue, the slip text and
/// everything downstream are mode-blind; only HOW a printer request is
/// resolved differs:
///
/// <list type="bullet">
/// <item>OnPrem validates against this machine's installed printers —
/// today's proven behaviour, byte-for-byte.</item>
/// <item>Cloud stores what the client asked for and leaves resolution to the
/// Phase 3 shop-side print agent. The cloud API must be print-free and
/// OS-agnostic (roadmap Phase 2): no component in a Cloud process may touch
/// winspool, or every enqueue would 500 on the Linux host with a
/// <c>DllNotFoundException</c> nobody can fix server-side.</item>
/// </list>
/// </summary>
public interface IPrintDispatcher
{
    /// <summary>The printer name to persist with the queued job.
    /// OnPrem resolves and VALIDATES the request against the installed
    /// printers, throwing <see cref="InvalidOperationException"/> with a
    /// user-facing message when it is not installed (or no Windows default
    /// exists) — the caller maps that to 400. Cloud passes the requested
    /// name through unvalidated: nothing local can validate a printer that
    /// lives in the shop.</summary>
    string ResolvePrinter(string? requested);

    /// <summary>Installed printers for the frontend's printer picker: the
    /// Windows default plus every installed printer (OnPrem), or an empty
    /// list (Cloud — printers are shop-side and their names come from the
    /// Printers CRUD, not from this machine).</summary>
    (string? DefaultPrinter, IReadOnlyList<string> Printers) LocalPrinters();
}
