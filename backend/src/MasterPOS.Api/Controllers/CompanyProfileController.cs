using MasterPOS.Application.Common;
using MasterPOS.Application.Settings;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace MasterPOS.Api.Controllers;

[Authorize]
[ApiController]
[Route("api/settings/company-profile")]
public class CompanyProfileController : ControllerBase
{
    private readonly ICompanyProfileService _profile;

    public CompanyProfileController(ICompanyProfileService profile) => _profile = profile;

    [HttpGet]
    public async Task<ActionResult<CompanyProfileDto>> Get(CancellationToken ct)
    {
        var dto = await _profile.GetAsync(ct);
        // The token's company no longer exists (database swapped/restored
        // under a live session): that session is dead — answer 401 so the
        // client clears it and returns to setup/login instead of showing a
        // raw 500 on the Settings page.
        if (dto is null)
            return Unauthorized(new { message = "Your session is no longer valid — sign in again." });
        return Ok(dto);
    }

    [HttpPut]
    public async Task<ActionResult<CompanyProfileDto>> Update(UpdateCompanyProfileRequest request, CancellationToken ct)
    {
        try { return Ok(await _profile.UpdateAsync(request, ct)); }
        catch (AppException ex) { return BadRequest(new { message = ex.Message }); }
    }
}