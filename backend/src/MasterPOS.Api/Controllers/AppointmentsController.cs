using MasterPOS.Application.Appointments;
using MasterPOS.Application.Common;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace MasterPOS.Api.Controllers;

/// <summary>Barber/salon booking schedule: day/week listing, manual entry,
/// status changes (Booked/Completed/Cancelled/NoShow). Standalone module —
/// appointments never post to stock or the ledger.</summary>
[Authorize]
[ApiController]
[Route("api/appointments")]
public class AppointmentsController : ControllerBase
{
    private readonly IAppointmentService _appointments;

    public AppointmentsController(IAppointmentService appointments) => _appointments = appointments;

    [HttpGet]
    public async Task<ActionResult<IReadOnlyList<AppointmentDto>>> List(
        [FromQuery] DateOnly? fromDate, [FromQuery] DateOnly? toDate, [FromQuery] string? status,
        [FromQuery] string? staffName, [FromQuery] string? search, [FromQuery] Guid? branchId,
        CancellationToken ct)
    {
        try { return Ok(await _appointments.ListAsync(fromDate, toDate, status, staffName, search, branchId, ct)); }
        catch (AppException ex) { return BadRequest(new { message = ex.Message }); }
    }

    [HttpGet("{id:guid}")]
    public async Task<ActionResult<AppointmentDto>> Get(Guid id, CancellationToken ct)
    {
        try { return Ok(await _appointments.GetAsync(id, ct)); }
        catch (AppException ex) { return NotFound(new { message = ex.Message }); }
    }

    /// <summary>Pick-or-type dropdown data: distinct services and barbers
    /// from past bookings, most-used first.</summary>
    [HttpGet("options")]
    public async Task<ActionResult<AppointmentOptionsDto>> Options(CancellationToken ct)
        => Ok(await _appointments.GetOptionsAsync(ct));

    [HttpPost]
    public async Task<ActionResult<AppointmentDto>> Create(CreateAppointmentRequest request, CancellationToken ct)
    {
        try { return Ok(await _appointments.CreateAsync(request, ct)); }
        catch (AppException ex) { return BadRequest(new { message = ex.Message }); }
    }

    [HttpPut("{id:guid}")]
    public async Task<ActionResult<AppointmentDto>> Update(Guid id, UpdateAppointmentRequest request, CancellationToken ct)
    {
        try { return Ok(await _appointments.UpdateAsync(id, request, ct)); }
        catch (AppException ex) when (ex.Message == "Appointment not found.") { return NotFound(new { message = ex.Message }); }
        catch (AppException ex) { return BadRequest(new { message = ex.Message }); }
    }

    [HttpPut("{id:guid}/status")]
    public async Task<ActionResult<AppointmentDto>> UpdateStatus(Guid id, UpdateAppointmentStatusRequest request, CancellationToken ct)
    {
        try { return Ok(await _appointments.UpdateStatusAsync(id, request, ct)); }
        catch (AppException ex) when (ex.Message == "Appointment not found.") { return NotFound(new { message = ex.Message }); }
        catch (AppException ex) { return BadRequest(new { message = ex.Message }); }
    }

    [HttpDelete("{id:guid}")]
    public async Task<IActionResult> Delete(Guid id, CancellationToken ct)
    {
        try { await _appointments.DeleteAsync(id, ct); return NoContent(); }
        catch (AppException ex) when (ex.Message == "Appointment not found.") { return NotFound(new { message = ex.Message }); }
        catch (AppException ex) { return Conflict(new { message = ex.Message }); }
    }
}
