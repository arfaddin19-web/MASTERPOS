namespace MasterPOS.Application.Printing;

/// <summary>Who is polling: the agent-scope resolved from the agent JWT's
/// claims by the controller (PrintAgentController). Company/branch come from
/// claims minted server-side at enrollment — never from a request body — so
/// a forged body cannot widen scope. Built once per request and passed
/// explicitly, exactly like the rest of Application stays free of
/// ClaimsPrincipal plumbing.</summary>
public sealed record AgentScope(Guid CompanyId, Guid BranchId, Guid AgentId, string DeviceId);

/// <summary>One-time enrollment code, returned ONCE at creation (the hash
/// is all that is stored — PRINT-AGENT-PROTOCOL §4.2).</summary>
public sealed record EnrollCodeDto(string Code, DateTime ExpiresAtUtc, Guid BranchId, string Name);

/// <summary>The agent's first credential: a long-lived JWT bound to the
/// (company, branch, device) triple the enrollment code carried.</summary>
public sealed record EnrollResultDto(
    string Token, DateTime ExpiresAtUtc, Guid AgentId, Guid CompanyId, Guid BranchId);

/// <summary>A leased slip as the agent sees it — everything needed to
/// compose raw bytes locally, plus the lease expiry it must finish within.</summary>
public sealed record AgentJobDto(
    Guid Id,
    string Printer,
    string DocName,
    string Text,
    string? QrPayload,
    int Copies,
    bool Cut,
    DateTime CreatedAtUtc,
    DateTime LeaseExpiresAtUtc);

/// <summary>One enrolled agent as the admin sees it (Settings → Terminals,
/// slice 3e): heartbeat freshness is the "is my agent actually polling?"
/// answer a cloud admin needs without server access.</summary>
public sealed record AgentStatusDto(
    Guid AgentId,
    string DeviceId,
    string TerminalName,
    Guid BranchId,
    DateTime? LastSeenUtc,
    string? AgentVersion,
    bool Online);
