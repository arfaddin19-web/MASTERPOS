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
        => Ok(await _profile.GetAsync(ct));

    [HttpPut]
    public async Task<ActionResult<CompanyProfileDto>> Update(UpdateCompanyProfileRequest request, CancellationToken ct)
    {
        try { return Ok(await _profile.UpdateAsync(request, ct)); }
        catch (AppException ex) { return BadRequest(new { message = ex.Message }); }
    }
}