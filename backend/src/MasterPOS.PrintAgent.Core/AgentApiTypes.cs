namespace MasterPOS.PrintAgent.Core;

/// <summary>How an agent-side API call ended — the tray maps these to
/// human states (protocol §10.5), the engine maps them to loop decisions
/// (§5): keep polling, back off, or stop and wait for a human.</summary>
public enum ApiOutcome
{
    /// <summary>2xx with a usable body.</summary>
    Ok,

    /// <summary>Network/DNS/TLS/timeout — the server may be down or the
    /// line dropped. Retry with backoff; never a fatal state.</summary>
    Network,

    /// <summary>401 that is NOT a revocation (bad enrollment code, token
    /// rejected outright). Fatal for enroll; for a poll it means the token
    /// itself is no longer accepted → re-enrollment needed.</summary>
    Unauthorized,

    /// <summary>401 "Agent is revoked." — released from Settings →
    /// Terminals. Fatal until a human re-enrolls.</summary>
    Revoked,

    /// <summary>402 — the site is license-blocked. Not fatal: it can clear
    /// on its own, so the loop keeps polling slowly (§10.5).</summary>
    Locked,

    /// <summary>409 — this install drains locally (PrintJobs:Mode =
    /// LocalQueue). Fatal: an agent must never race the local drainer.</summary>
    LocalQueueConflict,

    /// <summary>4xx we did not expect / 5xx — the server saw us but could
    /// not serve. Retry with backoff.</summary>
    ServerError,
}

public sealed record ApiResult<T>(ApiOutcome Outcome, T? Value, string? Message, int? StatusCode)
{
    public bool Ok => Outcome == ApiOutcome.Ok;
}

/// <summary>One leased slip exactly as the wire carries it (camelCase —
/// matches the server's <c>AgentJobDto</c>, protocol §9).</summary>
public sealed record PollJob(
    Guid Id,
    string Printer,
    string DocName,
    string Text,
    string? QrPayload,
    int Copies,
    bool Cut,
    DateTime CreatedAtUtc,
    DateTime LeaseExpiresAtUtc);

public sealed record EnrollResult(
    string Token, DateTime ExpiresAtUtc, Guid AgentId, Guid CompanyId, Guid BranchId);

/// <summary>The three agent endpoints (protocol §9) — an interface so the
/// engine's loop can be tested against a scripted fake, and so the real
/// client's wire shapes can be pinned by an integration test against the
/// live host.</summary>
public interface IPrintAgentApi
{
    Task<ApiResult<EnrollResult>> EnrollAsync(
        string code, string name, CancellationToken ct);

    Task<ApiResult<IReadOnlyList<PollJob>>> PollAsync(
        IReadOnlyList<string> printers, int waitSeconds, string version, CancellationToken ct);

    Task<ApiResult<bool>> AckAsync(Guid jobId, string outcome, string? error, CancellationToken ct);
}
