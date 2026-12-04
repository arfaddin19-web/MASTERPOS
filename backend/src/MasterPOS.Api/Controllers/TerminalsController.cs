using MasterPOS.Application.Common;
using MasterPOS.Application.Masters;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace MasterPOS.Api.Controllers;

[Authorize]
[ApiController]
[Route("api/masters/terminals")]
public class TerminalsController : ControllerBase
{
    private readonly ITerminalService _terminals;

    public TerminalsController(ITerminalService terminals) => _terminals = terminals;

    [HttpGet]
    public async Task<ActionResult<IReadOnlyList<TerminalDto>>> List([FromQuery] Guid? branchId, [FromQuery] bool activeOnly, CancellationToken ct)
        => Ok(await _terminals.ListAsync(branchId, activeOnly, ct));

    [HttpGet("{id:guid}")]
    public async Task<ActionResult<TerminalDto>> Get(Guid id, CancellationToken ct)
    {
        try { return Ok(await _terminals.GetAsync(id, ct)); }
        catch (AppException ex) { return NotFound(new { message = ex.Message }); }
    }

    [HttpPost]
    public async Task<ActionResult<TerminalDto>> Create(CreateTerminalRequest request, CancellationToken ct)
    {
        try { return Ok(await _terminals.CreateAsync(request, ct)); }
        catch (AppException ex) { return BadRequest(new { message = ex.Message }); }
    }

    [HttpPut("{id:guid}")]
    public async Task<ActionResult<TerminalDto>> Update(Guid id, UpdateTerminalRequest request, CancellationToken ct)
    {
        try { return Ok(await _terminals.UpdateAsync(id, request, ct)); }
        catch (AppException ex) when (ex.Message == "Terminal not found.") { return NotFound(new { message = ex.Message }); }
        catch (AppException ex) { return BadRequest(new { message = ex.Message }); }
    }

    [HttpPut("{id:guid}/active")]
    public async Task<ActionResult<TerminalDto>> SetActive(Guid id, SetTerminalActiveRequest request, CancellationToken ct)
    {
        try { return Ok(await _terminals.SetActiveAsync(id, request, ct)); }
        catch (AppException ex) when (ex.Message == "Terminal not found.") { return NotFound(new { message = ex.Message }); }
        catch (AppException ex) { return BadRequest(new { message = ex.Message }); }
    }

    [HttpDelete("{id:guid}")]
    public async Task<IActionResult> Delete(Guid id, CancellationToken ct)
    {
        try { await _terminals.DeleteAsync(id, ct); return NoContent(); }
        catch (AppException ex) when (ex.Message == "Terminal not found.") { return NotFound(new { message = ex.Message }); }
        catch (AppException ex) { return Conflict(new { message = ex.Message }); }
    }
}