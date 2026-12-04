using MasterPOS.Application.Common;
using MasterPOS.Application.Masters;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace MasterPOS.Api.Controllers;

[Authorize]
[ApiController]
[Route("api/masters/loyalty-settings")]
public class LoyaltySettingsController : ControllerBase
{
    private readonly ILoyaltySettingsService _settings;

    public LoyaltySettingsController(ILoyaltySettingsService settings) => _settings = settings;

    [HttpGet]
    public async Task<ActionResult<LoyaltySettingsDto>> Get(CancellationToken ct)
        => Ok(await _settings.GetAsync(ct));

    [HttpPut]
    public async Task<ActionResult<LoyaltySettingsDto>> Update(UpdateLoyaltySettingsRequest request, CancellationToken ct)
    {
        try { return Ok(await _settings.UpdateAsync(request, ct)); }
        catch (AppException ex) { return BadRequest(new { message = ex.Message }); }
    }
}