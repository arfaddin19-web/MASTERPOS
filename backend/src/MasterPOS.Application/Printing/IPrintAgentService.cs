namespace MasterPOS.Application.Printing;

/// <summary>
/// The Phase 3 print-agent protocol server side (PRINT-AGENT-PROTOCOL §9):
/// enrollment-code minting, the anonymous code exchange, the long-poll
/// lease, and outcome acks. The lease is the ONLY writer that may move a
/// row to <c>Leased</c> — an atomic claim so two agents can never hold the
/// same job (protocol §6.2).
///
/// Scope (company/branch/agent/device) is passed in as an <see cref=
/// "AgentScope"/> built from the agent JWT's claims by the controller;
/// nothing here reads <c>ICurrentUserContext</c> (agent requests carry no
/// user) except <see cref="CreateEnrollCodeAsync"/>, which runs as an
/// authenticated Admin.
/// </summary>
public interface IPrintAgentService
{
    /// <summary>Mints a one-time 24 h enrollment code for the calling
    /// admin's company (Admin only, controller-enforced). The plaintext code
    /// is returned exactly once.</summary>
    Task<EnrollCodeDto> CreateEnrollCodeAsync(Guid? branchId, string? name, CancellationToken ct = default);

    /// <summary>Exchanges a code for the agent JWT and upserts the
    /// DeviceBindings identity row. Returns null for ANY invalid code
    /// (unknown / consumed / expired) so the controller can answer with one
    /// uniform 401 — the response must never say WHICH of the three, or it
    /// becomes a code-existence oracle.</summary>
    Task<EnrollResultDto?> EnrollAsync(
        string code, string deviceId, string name, string? version, CancellationToken ct = default);

    /// <summary>Long-poll (protocol §5): stamps the heartbeat, then loops
    /// the atomic lease until a job arrives, <paramref name="waitSeconds"/>
    /// elapses (clamped ≤30), or the client disconnects. Returns an empty
    /// list in the latter two cases — never throws for "no work".</summary>
    Task<IReadOnlyList<AgentJobDto>> PollAsync(
        AgentScope scope, IReadOnlyList<string> printers, string? version, int waitSeconds,
        CancellationToken ct = default);

    /// <summary>Records a lease outcome. Success/Failed must come from the
    /// lease's owner; anyone else gets a "lease lost" error (the controller
    /// maps it to 409). Re-acking an already-Success job is a no-op so the
    /// agent's ack retry loop is idempotent.</summary>
    Task AckAsync(AgentScope scope, Guid jobId, string? outcome, string? error, CancellationToken ct = default);

    /// <summary>Admin status view (slice 3e): every live agent binding —
    /// TerminalName, heartbeat, reported build, and an Online flag from the
    /// heartbeat's freshness. Soft-deleted (revoked) agents drop out.</summary>
    Task<IReadOnlyList<AgentStatusDto>> ListAgentsAsync(CancellationToken ct = default);
}
