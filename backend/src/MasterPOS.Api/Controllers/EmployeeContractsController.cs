using MasterPOS.Application.Common;
using MasterPOS.Application.Workforce;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace MasterPOS.Api.Controllers;

[Authorize]
[ApiController]
[Route("api/workforce/contracts")]
public class EmployeeContractsController : ControllerBase
{
    private readonly IEmployeeContractService _contracts;

    public EmployeeContractsController(IEmployeeContractService contracts) => _contracts = contracts;

    [HttpGet]
    public async Task<ActionResult<IReadOnlyList<EmployeeContractDto>>> List(
        [FromQuery] Guid? employeeId, [FromQuery] bool activeOnly, CancellationToken ct)
        => Ok(await _contracts.ListAsync(employeeId, activeOnly, ct));

    [HttpPost]
    public async Task<ActionResult<EmployeeContractDto>> Create(CreateEmployeeContractRequest request, CancellationToken ct)
    {
        try { return Ok(await _contracts.CreateAsync(request, ct)); }
        catch (AppException ex) { return BadRequest(new { message = ex.Message }); }
    }

    [HttpPut("{id:guid}")]
    public async Task<ActionResult<EmployeeContractDto>> Update(Guid id, UpdateEmployeeContractRequest request, CancellationToken ct)
    {
        try { return Ok(await _contracts.UpdateAsync(id, request, ct)); }
        catch (AppException ex) when (ex.Message == "Contract not found.") { return NotFound(new { message = ex.Message }); }
        catch (AppException ex) { return BadRequest(new { message = ex.Message }); }
    }

    [HttpDelete("{id:guid}")]
    public async Task<IActionResult> Delete(Guid id, CancellationToken ct)
    {
        try { await _contracts.DeleteAsync(id, ct); return NoContent(); }
        catch (AppException ex) when (ex.Message == "Contract not found.") { return NotFound(new { message = ex.Message }); }
        catch (AppException ex) { return BadRequest(new { message = ex.Message }); }
    }
}