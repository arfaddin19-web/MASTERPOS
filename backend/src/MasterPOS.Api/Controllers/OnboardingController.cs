using MasterPOS.Application.Common;
using MasterPOS.Application.Setup;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace MasterPOS.Api.Controllers;

/// <summary>
/// Cloud onboarding — provisions an ADDITIONAL tenant on a host that already
/// has companies (SAAS-ROADMAP Phase 1). The first-time wizard owns the FIRST
/// company; this endpoint owns every one after it, which is why it is the
/// admin-only, repeatable counterpart rather than a second call into setup.
///
/// TWO GATES, both deliberate:
///
/// 1. ROLE — <c>[Authorize(Roles = "Admin")]</c>. The JWT already carries the
///    role name as a ClaimTypes.Role claim (JwtTokenService, with
///    DefaultMapInboundClaims = false so it is not remapped), so this needs no
///    new claim or permission row. Only a tenant's own Admin may add companies.
///
/// 2. MODE — Cloud only. Creating a second company on an OnPrem install would
///    break that install's single-company assumption: AuthService's unscoped
///    username lookup would then match two rows for "admin" (§4.6) and login
///    would start throwing instead of authenticating. The check lives HERE,
///    at the edge, because Application services are mode-blind by design
///    (roadmap §4.2) — the service does provisioning, the edge decides whether
///    this deployment is allowed to provision at all.
/// </summary>
[Authorize(Roles = "Admin")]
[ApiController]
[Route("api/onboarding")]
public class OnboardingController : ControllerBase
{
    private readonly ISetupService _setup;
    private readonly IConfiguration _configuration;

    public OnboardingController(ISetupService setup, IConfiguration configuration)
    {
        _setup = setup;
        _configuration = configuration;
    }

    [HttpPost]
    public async Task<ActionResult<SetupCompanyResponse>> Onboard(OnboardCompanyRequest request, CancellationToken ct)
    {
        if (!IsCloudMode())
            return StatusCode(StatusCodes.Status403Forbidden, new
            {
                message = "Onboarding is only available in Cloud mode. On a local install the first-time " +
                          "setup wizard creates the single company this install supports.",
            });

        try
        {
            return Ok(await _setup.OnboardCompanyAsync(request, ct));
        }
        catch (AppException ex)
        {
            return BadRequest(new { message = ex.Message });
        }
    }

    private bool IsCloudMode() =>
        string.Equals(_configuration["Deployment:Mode"], "Cloud", StringComparison.OrdinalIgnoreCase);
}
