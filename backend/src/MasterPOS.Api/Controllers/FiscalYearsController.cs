using MasterPOS.Application.Common;
using MasterPOS.Application.Settings;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace MasterPOS.Api.Controllers;

[Authorize]
[ApiController]
[Route("api/settings/fiscal-years")]
public class FiscalYearsController : ControllerBase
{
    private readonly IFiscalYearService _fiscalYears;

    public FiscalYearsController(IFiscalYearService fiscalYears) => _fiscalYears = fiscalYears;

    [HttpGet]
    public async Task<ActionResult<IReadOnlyList<FiscalYearDto>>> Get(CancellationToken ct)
        => Ok(await _fiscalYears.GetAsync(ct));

    [HttpPost]
    public async Task<ActionResult<FiscalYearDto>> Create(CreateFiscalYearRequest request, CancellationToken ct)
    {
        try { return Ok(await _fiscalYears.CreateAsync(request, ct)); }
        catch (AppException ex) { return BadRequest(new { message = ex.Message }); }
    }

    [HttpPut("{id:guid}")]
    public async Task<ActionResult<FiscalYearDto>> Update(Guid id, UpdateFiscalYearRequest request, CancellationToken ct)
    {
        try { return Ok(await _fiscalYears.UpdateAsync(id, request, ct)); }
        catch (AppException ex) { return BadRequest(new { message = ex.Message }); }
    }

    [HttpPut("{id:guid}/current")]
    public async Task<ActionResult<FiscalYearDto>> SetCurrent(Guid id, CancellationToken ct)
    {
        try { return Ok(await _fiscalYears.SetCurrentAsync(id, ct)); }
        catch (AppException ex) { return BadRequest(new { message = ex.Message }); }
    }

    [HttpDelete("{id:guid}")]
    public async Task<IActionResult> Remove(Guid id, CancellationToken ct)
    {
        try { await _fiscalYears.RemoveAsync(id, ct); return NoContent(); }
        catch (AppException ex) { return BadRequest(new { message = ex.Message }); }
    }
}