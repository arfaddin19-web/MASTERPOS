using MasterPOS.Application.Appointments;
using MasterPOS.Application.Common;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace MasterPOS.Api.Controllers;

/// <summary>Appointment reports: the register (date-range detail list) and the
/// period summary (status / per-day / per-staff breakdowns incl. revenue from
/// completed appointments).</summary>
[Authorize]
[ApiController]
[Route("api/appointments/reports")]
public class AppointmentsReportsController : ControllerBase
{
    private readonly IAppointmentService _appointments;

    public AppointmentsReportsController(IAppointmentService appointments) => _appointments = appointments;

    [HttpGet("register")]
    public async Task<ActionResult<AppointmentRegisterDto>> Register(
        [FromQuery] DateOnly fromDate, [FromQuery] DateOnly toDate,
        [FromQuery] string? status, [FromQuery] string? staffName, [FromQuery] Guid? branchId,
        CancellationToken ct)
    {
        try { return Ok(await _appointments.GetRegisterAsync(fromDate, toDate, status, staffName, branchId, ct)); }
        catch (AppException ex) { return BadRequest(new { message = ex.Message }); }
    }

    [HttpGet("summary")]
    public async Task<ActionResult<AppointmentSummaryDto>> Summary(
        [FromQuery] DateOnly fromDate, [FromQuery] DateOnly toDate, [FromQuery] Guid? branchId,
        CancellationToken ct)
    {
        try { return Ok(await _appointments.GetSummaryAsync(fromDate, toDate, branchId, ct)); }
        catch (AppException ex) { return BadRequest(new { message = ex.Message }); }
    }
}
