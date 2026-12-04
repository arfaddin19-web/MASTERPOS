using MasterPOS.Application.Common;
using MasterPOS.Application.Workforce;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace MasterPOS.Api.Controllers;

[Authorize]
[ApiController]
[Route("api/workforce/salary-components")]
public class SalaryComponentsController : ControllerBase
{
    private readonly ISalaryStructureService _structure;

    public SalaryComponentsController(ISalaryStructureService structure) => _structure = structure;

    [HttpGet]
    public async Task<ActionResult<IReadOnlyList<SalaryComponentDto>>> List(CancellationToken ct)
        => Ok(await _structure.ListComponentsAsync(ct));

    [HttpPost]
    public async Task<ActionResult<SalaryComponentDto>> Create(UpsertSalaryComponentRequest request, CancellationToken ct)
    {
        try { return Ok(await _structure.CreateComponentAsync(request, ct)); }
        catch (AppException ex) { return BadRequest(new { message = ex.Message }); }
    }

    [HttpPut("{id:guid}")]
    public async Task<ActionResult<SalaryComponentDto>> Update(Guid id, UpsertSalaryComponentRequest request, CancellationToken ct)
    {
        try { return Ok(await _structure.UpdateComponentAsync(id, request, ct)); }
        catch (AppException ex) when (ex.Message == "Salary component not found.") { return NotFound(new { message = ex.Message }); }
        catch (AppException ex) { return BadRequest(new { message = ex.Message }); }
    }

    [HttpDelete("{id:guid}")]
    public async Task<IActionResult> Delete(Guid id, CancellationToken ct)
    {
        try { await _structure.DeleteComponentAsync(id, ct); return NoContent(); }
        catch (AppException ex) when (ex.Message == "Salary component not found.") { return NotFound(new { message = ex.Message }); }
        catch (AppException ex) { return BadRequest(new { message = ex.Message }); }
    }
}

[Authorize]
[ApiController]
[Route("api/workforce/salary-structure")]
public class EmployeeSalaryStructureController : ControllerBase
{
    private readonly ISalaryStructureService _structure;

    public EmployeeSalaryStructureController(ISalaryStructureService structure) => _structure = structure;

    [HttpGet]
    public async Task<ActionResult<EmployeeSalaryStructureDto>> Get([FromQuery] Guid employeeId, CancellationToken ct)
    {
        try { return Ok(await _structure.GetEmployeeStructureAsync(employeeId, ct)); }
        catch (AppException ex) when (ex.Message == "The selected employee does not exist.") { return NotFound(new { message = ex.Message }); }
        catch (AppException ex) { return BadRequest(new { message = ex.Message }); }
    }

    [HttpGet("all")]
    public async Task<ActionResult<IReadOnlyList<EmployeeSalaryStructureDto>>> ListAll(CancellationToken ct)
        => Ok(await _structure.ListAllEmployeeStructuresAsync(ct));

    [HttpPost("apply-all")]
    public async Task<ActionResult<int>> ApplyToAll(ApplySalaryComponentToAllRequest request, CancellationToken ct)
    {
        try { return Ok(await _structure.ApplyComponentToAllAsync(request, ct)); }
        catch (AppException ex) when (ex.Message == "Salary component not found.") { return NotFound(new { message = ex.Message }); }
        catch (AppException ex) { return BadRequest(new { message = ex.Message }); }
    }

    [HttpPost]
    public async Task<ActionResult<EmployeeSalaryStructureDto>> Save(UpsertEmployeeSalaryStructureRequest request, CancellationToken ct)
    {
        try { return Ok(await _structure.SaveEmployeeStructureAsync(request, ct)); }
        catch (AppException ex) when (ex.Message == "The selected employee does not exist.") { return NotFound(new { message = ex.Message }); }
        catch (AppException ex) { return BadRequest(new { message = ex.Message }); }
    }
}