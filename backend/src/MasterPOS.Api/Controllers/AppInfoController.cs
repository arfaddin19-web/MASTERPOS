using MasterPOS.Application.Auth;
using MasterPOS.Application.Setup;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace MasterPOS.Api.Controllers;

/// <summary>Build/version metadata for the running API, shown in the SPA's
/// footer — plus the deployment mode, which the LOGIN screen needs before
/// any token exists — and, since the branded-host addition (11/24/2026), the
/// tenant the request's HOST names: when the caller arrived on a client
/// subdomain the response carries `org`/`orgName` so the login page can say
/// whose workspace this is before anyone types anything. Anonymous: none of
/// this is business data beyond the slug already present in the URL the
/// caller typed, and all of it is read pre-auth — the footer and the login
/// form are drawn before/around other authed calls.
///
/// `localOrg`/`localOrgName` (PARITY D4 — docs/PARITY-PLAN.md) are the
/// OTHER signal: the single organisation on a LOCAL install, so a local
/// login shows the same "Signing in to …" line a branded cloud address does.
/// The org-CODE field itself no longer exists in the form (owner decision
/// 2026-12-06) — `localOrg` is retained for completeness and `localOrgName`
/// is what the UI actually reads. Two signals, deliberately separate:
/// `org` says "this HOST already named a tenant" (Cloud only), `localOrg*`
/// says "this install has exactly one company" (mode-blind, never guessed).
/// A branded host is a Cloud concept, so OnPrem's resolver never returns one
/// and the two can never be confused — and a local install still resolves
/// LOGIN from the username alone; this only feeds the form.</summary>
[AllowAnonymous]
[ApiController]
[Route("api/app-info")]
public class AppInfoController : ControllerBase
{
    private readonly IConfiguration _configuration;
    private readonly ITenantResolver _tenantResolver;
    private readonly ISetupService _setup;
    private readonly ILogger<AppInfoController> _logger;

    public AppInfoController(
        IConfiguration configuration,
        ITenantResolver tenantResolver,
        ISetupService setup,
        ILogger<AppInfoController> logger)
        => (_configuration, _tenantResolver, _setup, _logger) =
            (configuration, tenantResolver, setup, logger);

    [HttpGet("version")]
    public async Task<ActionResult> Version(CancellationToken ct)
    {
        // Same key Program.cs forks its edge strategies on. Defaulted to
        // OnPrem exactly like the boot path does, so a missing key renders
        // the login form the byte-for-byte way it always shipped.
        var mode = _configuration["Deployment:Mode"] ?? "OnPrem";

        // Null on OnPrem and on any host that names no tenant (apex, bare
        // IP, unknown label) → the SPA keeps rendering the org field exactly
        // as before; only a branded host suppresses it.
        var tenant = await _tenantResolver.ResolveHostAsync(Request.Host.Host, ct);

        // The local install's own company (D4). Cosmetic by nature — it only
        // pre-fills a field OnPrem ignores — so it must NEVER be able to take
        // this endpoint down: the login screen calls it before any credential
        // exists, and a 500 here would leave the form stuck. SQL being down
        // is /api/health's answer, not a broken login page's.
        LocalOrgInfo? local = null;
        try
        {
            local = await _setup.GetLocalOrgAsync(ct);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            _logger.LogWarning(ex, "app-info: could not read the local organisation; degrading to an empty org field");
        }

        return Ok(new
        {
            version = ApiVersion.Current(),
            mode,
            org = tenant?.Slug,
            orgName = tenant?.Name,
            localOrg = local?.Slug,
            localOrgName = local?.Name,
            // The public booking page (/book) uses this to skip its
            // availability call entirely when the engine is off (QA BUG-005:
            // a disabled install logged a guaranteed 404 on every visit).
            // Absent key = disabled, exactly like the engine's own default.
            bookingEnabled = string.Equals(_configuration["BookingEngine:Enabled"], "true", StringComparison.OrdinalIgnoreCase),
        });
    }
}
