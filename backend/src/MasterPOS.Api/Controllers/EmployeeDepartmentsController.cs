using MasterPOS.Application.Common;
using MasterPOS.Application.Workforce;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace MasterPOS.Api.Controllers;

[Authorize]
[ApiController]
[Route("api/workforce/departments")]
public class EmployeeDepartmentsController : ControllerBase
{
    private readonly IEmployeeDepartmentService _departments;

    public EmployeeDepartmentsController(IEmployeeDepartmentService departments) => _departments = departments;

    [HttpGet]
    public async Task<ActionResult<IReadOnlyList<EmployeeDepartmentDto>>> List([FromQuery] bool activeOnly, CancellationToken ct)
        => Ok(await _departments.ListAsync(activeOnly, ct));

    [HttpPost]
    public async Task<ActionResult<EmployeeDepartmentDto>> Create(CreateEmployeeDepartmentRequest request, CancellationToken ct)
    {
        try { return Ok(await _departments.CreateAsync(request, ct)); }
        catch (AppException ex) { return BadRequest(new { message = ex.Message }); }
    }
}