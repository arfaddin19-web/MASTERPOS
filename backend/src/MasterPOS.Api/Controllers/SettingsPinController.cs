using MasterPOS.Application.Common;
using MasterPOS.Application.Settings;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace MasterPOS.Api.Controllers;

[Authorize]
[ApiController]
[Route("api/settings/pin")]
public class SettingsPinController : ControllerBase
{
    private readonly ISettingsPinService _pin;

    public SettingsPinController(ISettingsPinService pin) => _pin = pin;

    /// <summary>Whether a Settings PIN is configured (a boolean only — never the hash).</summary>
    [HttpGet("status")]
    public async Task<ActionResult<SettingsPinStatusDto>> Status(CancellationToken ct)
        => Ok(await _pin.GetStatusAsync(ct));

    /// <summary>Prove the PIN to unlock the Settings page.</summary>
    [HttpPost("verify")]
    public async Task<IActionResult> Verify([FromBody] VerifySettingsPinRequest request, CancellationToken ct)
    {
        try
        {
            await _pin.VerifyAsync(request, ct);
            return Ok();
        }
        catch (AppException ex) { return BadRequest(new { message = ex.Message }); }
    }

    /// <summary>Set (first time) or change (with the current PIN) the Settings PIN.</summary>
    [HttpPut]
    public async Task<IActionResult> Set([FromBody] SetSettingsPinRequest request, CancellationToken ct)
    {
        try
        {
            await _pin.SetPinAsync(request, ct);
            return Ok();
        }
        catch (AppException ex) { return BadRequest(new { message = ex.Message }); }
    }
}