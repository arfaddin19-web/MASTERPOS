using System.Security.Cryptography;
using System.Text;
using MasterPOS.Application.Auth;
using MasterPOS.Application.Common;
using MasterPOS.Domain.Masters;
using MasterPOS.Domain.Printing;
using MasterPOS.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace MasterPOS.Application.Printing;

/// <summary>
/// Server side of the print-agent protocol — see
/// docs/PRINT-AGENT-PROTOCOL.md for the why; this file is the how.
///
/// Three deliberate mechanics worth keeping in view while editing:
///
/// 1. **The lease is two statements, not one read-then-write.** A
///    <c>SELECT … WITH (UPDLOCK, READPAST)</c> picks candidate ids (concurrent
///    pollers skip each other's locked rows → disjoint sets), then ONE
///    guarded <c>UPDATE … WHERE Status='Pending' OR expired-Leased</c>
///    claims them. The status guard in the UPDATE is the real correctness
///    backstop: even if the hints misbehave, a row can only be claimed while
///    it is claimable, and the claimant stamps its own agent id — so two
///    agents can never both hold a job (protocol §6.2).
///
/// 2. **Lease = 120 s &gt; worst-case print (5 copies × 15 s = 75 s).** The
///    agent enforces the same per-copy timeout, so a lease can never expire
///    under a holder still legitimately printing; reclaim-while-printing is
///    ruled out by arithmetic, not by hope.
///
/// 3. **Uniform enrollment rejection.** Unknown, consumed and expired codes
///    all return null → one identical 401 — because distinguishing them
///    would tell an attacker which codes exist.
/// </summary>
public class PrintAgentService : IPrintAgentService
{
    /// <summary>How many jobs one lease hands over — mirrors the on-prem
    /// drainer's BatchMax so peak-hour behaviour matches.</summary>
    private const int BatchMax = 8;

    /// <summary>Lease duration; must exceed BatchMax-independent worst-case
    /// print time (see class comment).</summary>
    private static readonly TimeSpan LeaseDuration = TimeSpan.FromSeconds(120);

    private static readonly TimeSpan MaxWait = TimeSpan.FromSeconds(30);
    private static readonly TimeSpan WaitChunk = TimeSpan.FromSeconds(1);

    /// <summary>The ONE message every failed exchange produces (protocol §4.2).</summary>
    public const string InvalidCodeMessage = "Invalid or expired enrollment code.";

    /// <summary>The ONE message every revoked/unknown device produces (§4.4).</summary>
    public const string RevokedMessage = "Agent is revoked.";

    public const string LeaseLostMessage = "Lease lost — the job was reclaimed by another poll.";

    private readonly MasterPosDbContext _db;
    private readonly ITokenService _tokens;
    private readonly ICurrentUserContext _currentUser;
    private readonly IAuditLogger _audit;

    public PrintAgentService(
        MasterPosDbContext db, ITokenService tokens, ICurrentUserContext currentUser, IAuditLogger audit)
        => (_db, _tokens, _currentUser, _audit) = (db, tokens, currentUser, audit);

    // ---------------------------------------------------------------- codes

    public async Task<EnrollCodeDto> CreateEnrollCodeAsync(Guid? branchId, string? name, CancellationToken ct = default)
    {
        var companyId = _currentUser.CompanyId;
        if (companyId == Guid.Empty)
            throw new AppException("Cannot mint an enrollment code without an owning company.");

        var label = string.IsNullOrWhiteSpace(name) ? "Print Agent" : name.Trim();

        // Branch: explicit → must exist in THIS company (the claim company,
        // never the body's idea of tenancy); absent → the company's only
        // branch, else refuse to guess (protocol §4.2).
        Guid branch;
        if (branchId is { } explicitBranch)
        {
            var owned = await _db.Branches.AnyAsync(
                b => b.Id == explicitBranch && b.CompanyId == companyId && !b.IsDeleted, ct);
            if (!owned)
                throw new AppException("Branch not found.");
            branch = explicitBranch;
        }
        else
        {
            var candidates = await _db.Branches
                .Where(b => b.CompanyId == companyId && !b.IsDeleted)
                .Select(b => b.Id)
                .Take(2)
                .ToListAsync(ct);
            if (candidates.Count != 1)
                throw new AppException(
                    "This company has more than one branch — choose which branch the agent serves.");
            branch = candidates[0];
        }

        var code = GenerateCode();
        var now = DateTime.UtcNow;
        var row = new PrintAgentEnrollment
        {
            CompanyId = companyId,
            BranchId = branch,
            Name = label,
            CodeHash = Hash(code),
            CreatedAtUtc = now,
            ExpiresAtUtc = now.AddHours(24),
        };
        _db.PrintAgentEnrollments.Add(row);
        await _db.SaveChangesAsync(ct);

        // Fire AFTER SaveChanges, never rethrown (IAuditLogger contract): a
        // missing audit row must not lose the code the admin is about to
        // paste into an installer.
        await _audit.LogAsync(
            "Print agent code created", "PrintAgentEnrollment", row.Id,
            $"one-time enrollment code for agent '{label}' (branch {branch})", ct);

        return new EnrollCodeDto(code, row.ExpiresAtUtc, branch, label);
    }

    public async Task<EnrollResultDto?> EnrollAsync(
        string code, string deviceId, string name, string? version, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(code) || string.IsNullOrWhiteSpace(deviceId))
            return null;
        if (!Guid.TryParse(deviceId.Trim(), out var deviceGuid))
            return null; // the protocol carries a UUID; junk never reaches the table

        // Normalize BEFORE hashing so grouping/case can never matter:
        // "k3qf7-9xmd2" and "K3QF79XMD2" are the same code.
        var hash = Hash(code);
        var row = await _db.PrintAgentEnrollments.SingleOrDefaultAsync(e => e.CodeHash == hash, ct);
        var now = DateTime.UtcNow;
        if (row is null || row.ConsumedAtUtc is not null || row.ExpiresAtUtc < now)
            return null;

        // Branch the code points at must still exist (it may have been
        // soft-deleted since minting). A VALID code with a dead/ambiguous
        // branch gets a truthful 400 — the holder already possesses the
        // credential, so there is nothing left to protect here.
        var branch = row.BranchId;
        if (branch is null)
        {
            var candidates = await _db.Branches
                .Where(b => b.CompanyId == row.CompanyId && !b.IsDeleted)
                .Select(b => b.Id)
                .Take(2)
                .ToListAsync(ct);
            if (candidates.Count != 1)
                throw new AppException(
                    "This code has no branch and the company does not have exactly one — reissue the code from a branch.");
            branch = candidates[0];
        }
        else if (!await _db.Branches.AnyAsync(
                     b => b.Id == branch && b.CompanyId == row.CompanyId && !b.IsDeleted, ct))
        {
            throw new AppException("The branch this code was issued for no longer exists.");
        }

        var id = deviceGuid.ToString(); // canonical form for the unique index
        var label = BuildTerminalName(name);
        var version20 = string.IsNullOrWhiteSpace(version) ? null : version.Trim()[..Math.Min(version.Trim().Length, 20)];

        // One identity row per (company, device): re-enrollment upserts it
        // (fresh token, same sub) — a released row is soft-deleted, so a new
        // insert starts clean (unique filtered index, protocol §4.1).
        var binding = await _db.DeviceBindings.SingleOrDefaultAsync(
            b => b.CompanyId == row.CompanyId && b.DeviceId == id && !b.IsDeleted, ct);
        if (binding is null)
        {
            binding = new DeviceBinding
            {
                CompanyId = row.CompanyId,
                BranchId = branch.Value,
                DeviceId = id,
                TerminalName = label,
                LastSeenUtc = now,
                AgentVersion = version20,
            };
            _db.DeviceBindings.Add(binding);
        }
        else
        {
            binding.BranchId = branch.Value;
            binding.TerminalName = label;
            binding.LastSeenUtc = now;
            binding.AgentVersion = version20;
        }

        // Single-use: consume in the SAME transaction as the upsert, so a
        // crash between the two can never leave a live code behind.
        row.ConsumedAtUtc = now;
        await _db.SaveChangesAsync(ct);

        var (token, expiresAtUtc) = _tokens.CreateAgentToken(
            binding.Id, row.CompanyId, branch.Value, id);
        return new EnrollResultDto(token, expiresAtUtc, binding.Id, row.CompanyId, branch.Value);
    }

    // ----------------------------------------------------------------- poll

    public async Task<IReadOnlyList<AgentJobDto>> PollAsync(
        AgentScope scope, IReadOnlyList<string> printers, string? version, int waitSeconds,
        CancellationToken ct = default)
    {
        // Revocation check + heartbeat, once per request (protocol §4.4):
        // the binding row is the kill switch, and LastSeen/Version are how
        // the cloud admin sees "agent online" without an agent-state table.
        // A released device dies here with 401.
        var binding = await RequireBindingAsync(scope, ct);
        var now = DateTime.UtcNow;

        // The heartbeat is written as RAW SQL on purpose. Through the change
        // tracker the AuditTrailInterceptor would (a) stamp ModifiedByUserId
        // with the agent's `sub` — a DeviceBinding.Id, not a user id → FK
        // violation on AuditTrail_Users — and (b) append an audit-trail row
        // on EVERY poll (thousands per day per agent) for what is support
        // telemetry, not a business change. Raw SQL keeps it out of the
        // trail entirely; the loaded binding stays unmodified, so no
        // interceptor pass runs for this request at all.
        var trimmedVersion = version?.Trim();
        if (string.IsNullOrEmpty(trimmedVersion))
        {
            await _db.Database.ExecuteSqlInterpolatedAsync($"""
                UPDATE [Masters].[DeviceBindings]
                SET [LastSeenUtc] = {now}
                WHERE [Id] = {binding.Id} AND [CompanyId] = {scope.CompanyId} AND [IsDeleted] = 0
                """);
        }
        else
        {
            var version20 = trimmedVersion[..Math.Min(trimmedVersion.Length, 20)];
            await _db.Database.ExecuteSqlInterpolatedAsync($"""
                UPDATE [Masters].[DeviceBindings]
                SET [LastSeenUtc] = {now}, [AgentVersion] = {version20}
                WHERE [Id] = {binding.Id} AND [CompanyId] = {scope.CompanyId} AND [IsDeleted] = 0
                """);
        }

        // Long-poll loop (protocol §5): lease, else sleep a chunk, else
        // re-check — until work, deadline, or the client going away (the
        // disconnect surfaces as cancellation; an empty list is the right
        // answer there because nobody is listening anymore).
        var deadline = DateTime.UtcNow + TimeSpan.FromSeconds(Math.Clamp(waitSeconds, 0, (int)MaxWait.TotalSeconds));
        while (true)
        {
            var jobs = await LeaseOnceAsync(scope, printers, ct);
            if (jobs.Count > 0 || DateTime.UtcNow >= deadline)
                return jobs;
            try
            {
                await Task.Delay(WaitChunk, ct);
            }
            catch (OperationCanceledException)
            {
                return Array.Empty<AgentJobDto>();
            }
        }
    }

    /// <summary>One atomic claim attempt (see class comment, mechanic 1).</summary>
    private async Task<IReadOnlyList<AgentJobDto>> LeaseOnceAsync(
        AgentScope scope, IReadOnlyList<string> printers, CancellationToken ct)
    {
        var now = DateTime.UtcNow;
        var leaseUntil = now + LeaseDuration;

        // Case-insensitive distinct: SQL Server's default CI collation does
        // the matching, and the agent's list comes from printer enumeration
        // where casing can vary between calls. Cap the list — an agent with
        // hundreds of printers is a config bug, not a workload, and an
        // unbounded IN list is a parameter-bloat DoS surface on an endpoint
        // that (enroll aside) still costs only a valid agent token.
        var names = printers
            .Where(p => !string.IsNullOrWhiteSpace(p))
            .Select(p => p.Trim())
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .Take(50)
            .ToArray();

        // SELECT phase: candidate ids under UPDLOCK+READPAST — concurrent
        // pollers take disjoint rows (the canonical MSSQL queue pattern).
        var parameters = new List<object> { scope.CompanyId, scope.BranchId, scope.AgentId, now, leaseUntil };
        string printerClause;
        if (names.Length == 0)
        {
            // No printers on this box: only branch-agnostic empty-printer
            // jobs are eligible (they print on the agent's configured
            // default — protocol §7.3).
            printerClause = "[Printer] = ''";
        }
        else
        {
            var inParams = new List<string>(names.Length);
            foreach (var name in names)
            {
                inParams.Add($"@p{parameters.Count}");
                parameters.Add(name);
            }
            // Empty-name jobs go to ANY agent of the branch (§7.3).
            printerClause = $"([Printer] = '' OR [Printer] IN ({string.Join(",", inParams)}))";
        }

        var selectSql = $"""
            SELECT TOP ({BatchMax}) [Id]
            FROM [PrintJobs] WITH (UPDLOCK, READPAST)
            WHERE [CompanyId] = @p0
              AND ([BranchId] IS NULL OR [BranchId] = @p1)
              AND {printerClause}
              AND ([Status] = 'Pending' OR ([Status] = 'Leased' AND [LeasedUntilUtc] < @p3))
            ORDER BY [CreatedAtUtc]
            """;
        var candidates = await _db.Database.SqlQueryRaw<Guid>(selectSql, parameters.ToArray())
            .ToListAsync(ct);
        if (candidates.Count == 0)
            return Array.Empty<AgentJobDto>();

        // CLAIM phase: one guarded UPDATE. Re-checking claimability at
        // update time is what makes this safe even without the hints: a row
        // another poller already took no longer matches the WHERE, so it is
        // simply not claimed here (and the next poll picks up the rest).
        var idParams = new List<object> { scope.AgentId, leaseUntil, now };
        var idPlaceholders = new List<string>(candidates.Count);
        foreach (var id in candidates)
        {
            idPlaceholders.Add($"@p{idParams.Count}");
            idParams.Add(id);
        }
        var claimSql = $"""
            UPDATE [PrintJobs]
            SET [Status] = 'Leased', [LeasedBy] = @p0, [LeasedUntilUtc] = @p1
            WHERE [Id] IN ({string.Join(",", idPlaceholders)})
              AND ([Status] = 'Pending' OR ([Status] = 'Leased' AND [LeasedUntilUtc] < @p2))
            """;
        await _db.Database.ExecuteSqlRawAsync(claimSql, idParams, ct);

        // Load back ONLY what this claim actually took (LeasedBy = me) — rows
        // the guard rejected are still Pending for someone else.
        var jobs = await _db.PrintJobs
            .Where(j => candidates.Contains(j.Id)
                && j.Status == PrintJobStatus.Leased
                && j.LeasedBy == scope.AgentId)
            .OrderBy(j => j.CreatedAtUtc)
            .ToListAsync(ct);

        return jobs.Select(j => new AgentJobDto(
            j.Id, j.Printer, j.DocName, j.Text, j.QrPayload,
            j.Copies, j.Cut, j.CreatedAtUtc, j.LeasedUntilUtc ?? leaseUntil)).ToList();
    }

    // ------------------------------------------------------------------ ack

    public async Task AckAsync(AgentScope scope, Guid jobId, string? outcome, string? error, CancellationToken ct = default)
    {
        await RequireBindingAsync(scope, ct); // revoked mid-run → 401, no state change

        var job = await _db.PrintJobs
            .SingleOrDefaultAsync(j => j.Id == jobId && j.CompanyId == scope.CompanyId, ct);
        if (job is null)
            throw new AppException("Print job not found.");

        // Terminal already: the OWNER's retry is a no-op (the agent re-acks
        // until one lands — protocol §6.3), anyone else is told the lease is
        // gone. LeasedBy survives the terminal transition, which is what
        // tells the two apart.
        if (job.Status is PrintJobStatus.Success or PrintJobStatus.Failed)
        {
            if (job.LeasedBy == scope.AgentId)
                return;
            throw new AppException(LeaseLostMessage);
        }

        if (job.Status != PrintJobStatus.Leased || job.LeasedBy != scope.AgentId)
            throw new AppException(LeaseLostMessage);

        var normalized = outcome?.Trim();
        if (string.Equals(normalized, "Success", StringComparison.OrdinalIgnoreCase))
        {
            job.Status = PrintJobStatus.Success;
            job.ConsecutiveFailures = 0;
            job.CompletedAtUtc = DateTime.UtcNow;
            job.LastError = null;
        }
        else if (string.Equals(normalized, "Failed", StringComparison.OrdinalIgnoreCase))
        {
            job.Status = PrintJobStatus.Failed;
            job.ConsecutiveFailures += 1;
            job.CompletedAtUtc = DateTime.UtcNow;
            var message = (error ?? "Agent reported a failure with no detail.").Trim();
            job.LastError = message[..Math.Min(message.Length, 1000)];
        }
        else
        {
            throw new AppException("Ack outcome must be \"Success\" or \"Failed\".");
        }

        await _db.SaveChangesAsync(ct);
    }

    // --------------------------------------------------------------- helpers

    /// <summary>Online window: 3× the default 20 s poll hold plus margin.
    /// One missed poll is a network blip; three in a row is an agent nobody
    /// is watching (slice 3e).</summary>
    private static readonly TimeSpan OnlineWindow = TimeSpan.FromSeconds(90);

    public async Task<IReadOnlyList<AgentStatusDto>> ListAgentsAsync(CancellationToken ct = default)
    {
        // Agent rows are the bindings whose TerminalName carries the
        // "Agent: " marker set at enrollment (§4.1) — plain counter devices
        // never have it, so one filter separates the two populations.
        var cutoff = DateTime.UtcNow - OnlineWindow;
        var bindings = await _db.DeviceBindings
            .Where(b => !b.IsDeleted && b.TerminalName.StartsWith("Agent:"))
            .OrderBy(b => b.TerminalName)
            .ToListAsync(ct);

        return bindings.Select(b => new AgentStatusDto(
            b.Id,
            b.DeviceId,
            b.TerminalName,
            b.BranchId,
            b.LastSeenUtc,
            b.AgentVersion,
            b.LastSeenUtc is not null && b.LastSeenUtc >= cutoff)).ToList();
    }

    /// <summary>Scope's identity row must be alive (not released from
    /// Settings → Terminals) — this is what makes the 365-day agent token
    /// revocable per request (protocol §4.4).</summary>
    private async Task<DeviceBinding> RequireBindingAsync(AgentScope scope, CancellationToken ct)
    {
        var binding = await _db.DeviceBindings.SingleOrDefaultAsync(
            b => b.CompanyId == scope.CompanyId
                 && b.DeviceId == scope.DeviceId
                 && !b.IsDeleted, ct);
        return binding ?? throw new AppException(RevokedMessage);
    }

    /// <summary>20 chars of Crockford base32 (≈100 bits, no ambiguous
    /// glyphs) rendered as four hyphen groups for typing.</summary>
    private static string GenerateCode()
    {
        const string alphabet = "0123456789ABCDEFGHJKMNPQRSTVWXYZ";
        Span<byte> raw = stackalloc byte[20];
        RandomNumberGenerator.Fill(raw);
        var chars = new char[20];
        for (var i = 0; i < raw.Length; i++)
            chars[i] = alphabet[raw[i] % alphabet.Length]; // negligible bias over 32 symbols
        var s = new string(chars);
        return $"{s[..5]}-{s[5..10]}-{s[10..15]}-{s[15..20]}";
    }

    /// <summary>Uppercase + strip grouping so any human rendering of the
    /// same code hashes identically.</summary>
    private static string Hash(string code)
    {
        var normalized = code.Trim().Replace("-", "").ToUpperInvariant();
        return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(normalized)));
    }

    /// <summary>Settings → Terminals lists these rows, so the label carries
    /// the agent marker; 50 is the TerminalName column width.</summary>
    private static string BuildTerminalName(string? name)
    {
        var label = string.IsNullOrWhiteSpace(name) ? "Print Agent" : name.Trim();
        var full = $"Agent: {label}";
        return full[..Math.Min(full.Length, 50)];
    }
}
