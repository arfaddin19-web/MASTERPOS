using MasterPOS.Application.Auth;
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
/// before/around other authed calls.</summary>
[AllowAnonymous]
[ApiController]
[Route("api/app-info")]
public class AppInfoController : ControllerBase
{
    private readonly IConfiguration _configuration;
    private readonly ITenantResolver _tenantResolver;

    public AppInfoController(IConfiguration configuration, ITenantResolver tenantResolver)
        => (_configuration, _tenantResolver) = (configuration, tenantResolver);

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

        return Ok(new
        {
            version = ApiVersion.Current(),
            mode,
            org = tenant?.Slug,
            orgName = tenant?.Name,
        });
    }
}
