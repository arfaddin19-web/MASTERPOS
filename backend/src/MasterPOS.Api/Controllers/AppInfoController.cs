using MasterPOS.Application.Auth;
using MasterPOS.Application.Setup;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace MasterPOS.Api.Controllers;

/// <summary>Build/version metadata for the running API, shown in the SPA's
/// footer — plus the deployment mode, which the LOGIN screen needs before
/// any token exists (Cloud must show the organisation-code field, OnPrem must
/// not: SAAS-ROADMAP Phase 1, §4.6/§4.5) — and, since the branded-host
/// addition (11/24/2026), the tenant the request's HOST names: when the
/// caller arrived on a client subdomain the response carries `org`/`orgName`
/// so the login page can hide the org field and say whose workspace this is
/// before anyone types anything. Anonymous: none of this is business data
/// beyond the slug already present in the URL the caller typed, and all of
/// it is read pre-auth — the footer and the login form are drawn
/// before/around other authed calls.
///
/// `localOrg`/`localOrgName` (PARITY D4 — docs/PARITY-PLAN.md) are the
/// OTHER half of the org field: the single organisation on a LOCAL install,
/// so the form draws the identical three fields on both hosts and simply
/// knows what to pre-fill. Two signals, deliberately separate:
/// `org` says "this HOST already named a tenant → hide the field";
/// `localOrg` says "this install has exactly one company → offer its code".
/// A branded host is a Cloud concept, so OnPrem's resolver never returns
/// one and the two can never be confused — and a local install still
/// resolves LOGIN from the username alone; this only feeds the form.</summary>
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
        });
    }
}
