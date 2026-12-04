using MasterPOS.Application.Common;
using MasterPOS.Application.Masters;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace MasterPOS.Api.Controllers;

/// <summary>Device ↔ terminal registration. The POS gate calls
/// GET current on load (204 → show the register prompt) and POST bind when
/// the operator picks a register. The server enforces the result on every
/// session-open/bill-close regardless of what the UI does. Settings →
/// Terminals lists the bindings and can release one remotely.</summary>
[Authorize]
[ApiController]
[Route("api/devices")]
public class DeviceBindingsController : ControllerBase
{
    private readonly IDeviceBindingService _devices;

    public DeviceBindingsController(IDeviceBindingService devices) => _devices = devices;

    /// <summary>This browser's binding — 204 when it has never been
    /// registered (the frontend gates the POS on exactly that).</summary>
    [HttpGet("current")]
    public async Task<ActionResult<DeviceBindingDto>> Current(CancellationToken ct)
    {
        try
        {
            var binding = await _devices.GetCurrentAsync(ct);
            return binding is null ? NoContent() : Ok(binding);
        }
        catch (AppException ex) { return BadRequest(new { message = ex.Message }); }
    }

    /// <summary>Every registered device on this company (Settings → Terminals).</summary>
    [HttpGet]
    public async Task<ActionResult<IReadOnlyList<DeviceBindingDto>>> List(CancellationToken ct)
        => Ok(await _devices.ListAsync(ct));

    [HttpPost("bind")]
    public async Task<ActionResult<DeviceBindingDto>> Bind([FromBody] BindDeviceRequest request, CancellationToken ct)
    {
        try { return Ok(await _devices.BindAsync(request, ct)); }
        catch (AppException ex) { return BadRequest(new { message = ex.Message }); }
    }

    [HttpPost("unbind")]
    public async Task<IActionResult> Unbind([FromBody] UnbindDeviceRequest request, CancellationToken ct)
    {
        try { await _devices.UnbindAsync(request, ct); return NoContent(); }
        catch (AppException ex) { return BadRequest(new { message = ex.Message }); }
    }

    /// <summary>Release a device from Settings so its POS re-prompts
    /// registration — the admin fix for a counter registered to the wrong
    /// terminal. PIN-gated like re-binding.</summary>
    [HttpPost("{id:guid}/release")]
    public async Task<IActionResult> Release(Guid id, [FromBody] UnbindDeviceRequest request, CancellationToken ct)
    {
        try { await _devices.ReleaseAsync(id, request.Pin, ct); return NoContent(); }
        catch (AppException ex) when (ex.Message == "Device binding not found.")
        { return NotFound(new { message = ex.Message }); }
        catch (AppException ex) { return BadRequest(new { message = ex.Message }); }
    }
}