using MasterPOS.Application.Common;
using MasterPOS.Application.Printing;
using MasterPOS.Api.Printing;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;

namespace MasterPOS.Api.Controllers;

// ------------------------------------------------------------------ DTOs

public sealed class CreateEnrollCodeRequest
{
    /// <summary>Branch the agent will serve; null = the company's only
    /// branch (or a 400 when it has several — never guessed).</summary>
    public Guid? BranchId { get; set; }

    /// <summary>Human label for the agent (shown as "Agent: {name}" in
    /// Settings → Terminals).</summary>
    public string? Name { get; set; }
}

public sealed class EnrollRequest
{
    /// <summary>The one-time code an Admin minted (grouping/case-insensitive).</summary>
    public string? Code { get; set; }

    /// <summary>UUID the agent minted once and stored in its config file.</summary>
    public string? DeviceId { get; set; }

    public string? Name { get; set; }

    /// <summary>Agent build string — heartbeat only.</summary>
    public string? Version { get; set; }
}

public sealed class AgentPollRequest
{
    /// <summary>Server-side hold, clamped to ≤30 s (protocol §5).</summary>
    public int WaitSeconds { get; set; } = 20;

    /// <summary>Printer names installed on the agent's machine — the lease
    /// match key (protocol §7.3).</summary>
    public string[]? Printers { get; set; }

    public string? Version { get; set; }
}

public sealed class AgentAckRequest
{
    public string? Outcome { get; set; }

    public string? Error { get; set; }
}

// ------------------------------------------------------------ controller

/// <summary>
/// The Phase 3 print-agent protocol (docs/PRINT-AGENT-PROTOCOL.md §9).
///
/// Three gates run before any of this logic, in this order:
///  1. <see cref="AgentTokenGuardFilter"/> (global) — agent tokens
///     (<c>typ=agent</c>) are refused on every OTHER controller;
///  2. <c>[Authorize(Roles="Agent")]</c> — user tokens are refused HERE;
///  3. per-request binding lookup in the service — a released device
///     (Settings → Terminals) dies with 401 no matter what its token says.
///
/// The lease endpoint additionally reads the singleton
/// <see cref="PrintQueueMode"/>: a LocalQueue install answers 409 so an
/// agent can never race the in-process drainer (protocol §8) — both gates
/// read the same instance, so they cannot drift apart.
/// </summary>
[ApiController]
[Route("api/print/agent")]
public sealed class PrintAgentController(
    IPrintAgentService agents, IDeviceContext device, PrintQueueMode queueMode) : ControllerBase
{
    // -------------------------------------------------------- enrollment

    /// <summary>Mint a one-time enrollment code (Admin).</summary>
    [Authorize(Roles = "Admin")]
    [HttpPost("enroll-codes")]
    public async Task<ActionResult<object>> CreateEnrollCode(
        CreateEnrollCodeRequest request, CancellationToken ct)
    {
        try
        {
            var code = await agents.CreateEnrollCodeAsync(request.BranchId, request.Name, ct);
            return Ok(new
            {
                code = code.Code,
                expiresAtUtc = code.ExpiresAtUtc,
                branchId = code.BranchId,
                name = code.Name,
            });
        }
        catch (AppException ex)
        {
            return BadRequest(new { message = ex.Message });
        }
    }

    /// <summary>Exchange a code for the agent credential (anonymous — the
    /// code IS the credential; the uniform 401 never says whether the code
    /// was unknown, used, or expired).</summary>
    [AllowAnonymous]
    [EnableRateLimiting("auth")]
    [HttpPost("enroll")]
    public async Task<ActionResult<object>> Enroll(EnrollRequest request, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(request.Code)
            || string.IsNullOrWhiteSpace(request.DeviceId)
            || string.IsNullOrWhiteSpace(request.Name))
            return BadRequest(new { message = "code, deviceId and name are required." });

        try
        {
            var result = await agents.EnrollAsync(
                request.Code, request.DeviceId, request.Name, request.Version, ct);
            if (result is null)
                return Unauthorized(new { message = PrintAgentService.InvalidCodeMessage });

            return Ok(new
            {
                token = result.Token,
                expiresAtUtc = result.ExpiresAtUtc,
                agentId = result.AgentId,
                companyId = result.CompanyId,
                branchId = result.BranchId,
            });
        }
        catch (AppException ex)
        {
            // Valid code, broken branch situation — the holder already has
            // the credential, so a truthful message costs nothing.
            return BadRequest(new { message = ex.Message });
        }
    }

    // -------------------------------------------------------- status (3e)

    /// <summary>Every enrolled print agent with its heartbeat — the admin's
    /// "is my agent alive?" view (Settings → Terminals). Admin only;
    /// deliberately NOT <c>[AllowAgentToken]</c> — an agent has no business
    /// reading its own registry.</summary>
    [Authorize(Roles = "Admin")]
    [HttpGet("status")]
    public async Task<ActionResult<object>> Status(CancellationToken ct)
    {
        return Ok(new { agents = await agents.ListAgentsAsync(ct) });
    }

    // ------------------------------------------------------------- lease

    /// <summary>Long-poll for leased jobs (protocol §5/§6.2). Returns as
    /// soon as work exists, when the hold elapses, or when the client
    /// disconnects.</summary>
    [Authorize(Roles = "Agent")]
    [AllowAgentToken]
    [HttpPost("jobs")]
    public async Task<ActionResult<object>> Poll(AgentPollRequest request, CancellationToken ct)
    {
        if (queueMode.IsLocalQueue)
            return Conflict(new
            {
                message = "This install drains the print queue locally (PrintJobs:Mode = LocalQueue) — " +
                          "point the agent at a CloudRelay install instead.",
            });

        if (!TryReadScope(out var scope, out var scopeError))
            return Unauthorized(new { message = scopeError });

        // X-Device-Id must equal the token's deviceId claim: the header is
        // the codebase's device-identity convention (DeviceGate), the claim
        // is what was minted at enrollment — a split between the two means
        // someone is replaying a stolen token with their own header.
        if (!string.Equals(device.DeviceId?.Trim(), scope.DeviceId, StringComparison.OrdinalIgnoreCase))
            return Unauthorized(new { message = "X-Device-Id does not match the token." });

        var printers = request.Printers ?? Array.Empty<string>();
        try
        {
            var jobs = await agents.PollAsync(
                scope, printers, request.Version, request.WaitSeconds, ct);
            return Ok(new { jobs });
        }
        catch (AppException ex) when (ex.Message == PrintAgentService.RevokedMessage)
        {
            return Unauthorized(new { message = ex.Message });
        }
        catch (AppException ex)
        {
            return BadRequest(new { message = ex.Message });
        }
    }

    // --------------------------------------------------------------- ack

    /// <summary>Record a lease outcome (protocol §6.3).</summary>
    [Authorize(Roles = "Agent")]
    [AllowAgentToken]
    [HttpPost("jobs/{id:guid}/ack")]
    public async Task<ActionResult<object>> Ack(Guid id, AgentAckRequest request, CancellationToken ct)
    {
        if (!TryReadScope(out var scope, out var scopeError))
            return Unauthorized(new { message = scopeError });

        if (!string.Equals(device.DeviceId?.Trim(), scope.DeviceId, StringComparison.OrdinalIgnoreCase))
            return Unauthorized(new { message = "X-Device-Id does not match the token." });

        try
        {
            await agents.AckAsync(scope, id, request.Outcome, request.Error, ct);
            return Ok(new { });
        }
        catch (AppException ex) when (ex.Message == PrintAgentService.RevokedMessage)
        {
            return Unauthorized(new { message = ex.Message });
        }
        catch (AppException ex) when (ex.Message == PrintAgentService.LeaseLostMessage)
        {
            return Conflict(new { message = ex.Message });
        }
        catch (AppException ex) when (ex.Message == "Print job not found.")
        {
            return NotFound(new { message = ex.Message });
        }
        catch (AppException ex)
        {
            return BadRequest(new { message = ex.Message });
        }
    }

    // -------------------------------------------------------------- scope

    /// <summary>Builds the agent scope from JWT claims. Every field must be
    /// present and parseable — anything else means the caller is not a
    /// well-formed agent token, and the request dies here rather than
    /// reaching the database with a defaulted Guid.</summary>
    private bool TryReadScope(out AgentScope scope, out string error)
    {
        scope = null!;
        error = "Not a valid agent token.";

        if (!string.Equals(FindClaim("typ"), "agent", StringComparison.Ordinal))
            return false;
        if (!Guid.TryParse(FindClaim("agentId"), out var agentId)
            || !Guid.TryParse(FindClaim("companyId"), out var companyId)
            || !Guid.TryParse(FindClaim("branchId"), out var branchId)
            || string.IsNullOrWhiteSpace(FindClaim("deviceId")))
            return false;

        scope = new AgentScope(companyId, branchId, agentId, FindClaim("deviceId")!);
        return true;
    }

    private string? FindClaim(string type) => User.Claims.FirstOrDefault(c => c.Type == type)?.Value;
}
