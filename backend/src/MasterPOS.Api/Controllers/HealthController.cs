using MasterPOS.Application.Setup;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace MasterPOS.Api.Controllers;

/// <summary>
/// Uptime/readiness probe (SAAS-ROADMAP Phase 2: "uptime probe on
/// /api/health (add one if missing)"). Anonymous and explicitly exempted
/// from the license gate in Program.cs, so a probe always gets the truth
/// about the PROCESS + DATABASE regardless of auth or subscription state —
/// "locked" and "down" must be separately alertable, not one 402.
///
/// The database check is a real round-trip (the cheapest one the
/// Application layer already exposes): a health endpoint that never touches
/// SQL Server would happily report "ok" while the database is unreachable,
/// which is precisely the failure an uptime probe exists to catch.
/// </summary>
[AllowAnonymous]
[ApiController]
[Route("api/health")]
public sealed class HealthController(ISetupService setup, IConfiguration configuration) : ControllerBase
{
    [HttpGet]
    public async Task<ActionResult> Get(CancellationToken ct)
    {
        // Same key Program.cs forks its edge strategies on, defaulted to
        // OnPrem exactly like the boot path — the health body and the login
        // form can never disagree about which mode this process runs.
        var mode = configuration["Deployment:Mode"] ?? "OnPrem";
        var version = ApiVersion.Current();

        try
        {
            await setup.GetStatusAsync(ct);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            // Anything the database throws (unreachable host, login failure,
            // timeout) means the process cannot serve — 503 so the probe
            // alerts, with the cause reduced to a stable enum rather than a
            // raw exception message (never leak internals to an anonymous
            // caller).
            return StatusCode(503, new { status = "unavailable", database = "down", mode, version });
        }

        return Ok(new { status = "ok", database = "ok", mode, version });
    }
}
