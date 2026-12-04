using MasterPOS.Application.Common;
using MasterPOS.Application.Workforce;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace MasterPOS.Api.Controllers;

[Authorize]
[ApiController]
[Route("api/workforce/shifts")]
public class ShiftDefinitionsController : ControllerBase
{
    private readonly IShiftRosterService _shifts;

    public ShiftDefinitionsController(IShiftRosterService shifts) => _shifts = shifts;

    [HttpGet]
    public async Task<ActionResult<IReadOnlyList<ShiftDefinitionDto>>> List(CancellationToken ct)
        => Ok(await _shifts.ListShiftsAsync(ct));

    [HttpPost]
    public async Task<ActionResult<ShiftDefinitionDto>> Create(UpsertShiftRequest request, CancellationToken ct)
    {
        try { return Ok(await _shifts.CreateShiftAsync(request, ct)); }
        catch (AppException ex) { return BadRequest(new { message = ex.Message }); }
    }

    [HttpPut("{id:guid}")]
    public async Task<ActionResult<ShiftDefinitionDto>> Update(Guid id, UpsertShiftRequest request, CancellationToken ct)
    {
        try { return Ok(await _shifts.UpdateShiftAsync(id, request, ct)); }
        catch (AppException ex) when (ex.Message == "Shift not found.") { return NotFound(new { message = ex.Message }); }
        catch (AppException ex) { return BadRequest(new { message = ex.Message }); }
    }

    [HttpDelete("{id:guid}")]
    public async Task<IActionResult> Delete(Guid id, CancellationToken ct)
    {
        try { await _shifts.DeleteShiftAsync(id, ct); return NoContent(); }
        catch (AppException ex) when (ex.Message == "Shift not found.") { return NotFound(new { message = ex.Message }); }
        catch (AppException ex) { return BadRequest(new { message = ex.Message }); }
    }
}

[Authorize]
[ApiController]
[Route("api/workforce/roster")]
public class RosterController : ControllerBase
{
    private readonly IShiftRosterService _roster;

    public RosterController(IShiftRosterService roster) => _roster = roster;

    [HttpGet]
    public async Task<ActionResult<IReadOnlyList<RosterDto>>> List(
        [FromQuery] DateOnly fromDate, [FromQuery] DateOnly toDate, [FromQuery] Guid? employeeId, CancellationToken ct)
    {
        try { return Ok(await _roster.ListRosterAsync(fromDate, toDate, employeeId, ct)); }
        catch (AppException ex) { return BadRequest(new { message = ex.Message }); }
    }

    [HttpPost]
    public async Task<ActionResult<RosterDto>> Assign(AssignRosterRequest request, CancellationToken ct)
    {
        try { return Ok(await _roster.AssignAsync(request, ct)); }
        catch (AppException ex) { return BadRequest(new { message = ex.Message }); }
    }

    [HttpPost("bulk")]
    public async Task<ActionResult<int>> Bulk(BulkAssignRosterRequest request, CancellationToken ct)
    {
        try { return Ok(await _roster.BulkAssignAsync(request, ct)); }
        catch (AppException ex) { return BadRequest(new { message = ex.Message }); }
    }

    [HttpDelete("{employeeId:guid}/{rosterDate}")]
    public async Task<IActionResult> Delete(Guid employeeId, DateOnly rosterDate, CancellationToken ct)
    {
        try { await _roster.DeleteAsync(employeeId, rosterDate, ct); return NoContent(); }
        catch (AppException ex) when (ex.Message == "No roster row for that employee on that day.") { return NotFound(new { message = ex.Message }); }
        catch (AppException ex) { return BadRequest(new { message = ex.Message }); }
    }
}