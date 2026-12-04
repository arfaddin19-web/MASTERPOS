using MasterPOS.Application.Common;
using MasterPOS.Application.Settings;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace MasterPOS.Api.Controllers;

/// <summary>Branches — one business, several locations. Drives the branch
/// switcher: every operational scope (orders, vouchers, tables, printers,
/// payroll, warehouses) is stamped with a branch, and the active one travels
/// on each request as X-Branch-Id.</summary>
[Authorize]
[ApiController]
[Route("api/settings/branches")]
public class BranchesController : ControllerBase
{
    private readonly IBranchService _branches;

    public BranchesController(IBranchService branches) => _branches = branches;

    [HttpGet]
    public async Task<ActionResult<IReadOnlyList<BranchDto>>> List(CancellationToken ct)
    {
        try { return Ok(await _branches.ListAsync(ct)); }
        catch (AppException ex) { return BadRequest(new { message = ex.Message }); }
    }

    [HttpPost]
    public async Task<ActionResult<BranchDto>> Create(CreateBranchRequest request, CancellationToken ct)
    {
        try { return Ok(await _branches.CreateAsync(request, ct)); }
        catch (AppException ex) { return BadRequest(new { message = ex.Message }); }
    }

    [HttpPut("{id:guid}")]
    public async Task<ActionResult<BranchDto>> Update(Guid id, UpdateBranchRequest request, CancellationToken ct)
    {
        try { return Ok(await _branches.UpdateAsync(id, request, ct)); }
        catch (AppException ex) { return BadRequest(new { message = ex.Message }); }
    }

    [HttpDelete("{id:guid}")]
    public async Task<ActionResult> Delete(Guid id, CancellationToken ct)
    {
        try
        {
            await _branches.DeleteAsync(id, ct);
            return NoContent();
        }
        catch (AppException ex) { return BadRequest(new { message = ex.Message }); }
    }

    /// <summary>Copy the primary branch's items, parties and ledgers into this
    /// branch — the remedy for a branch created empty (or with the copy tick
    /// turned off). Idempotent: what the branch already has is skipped, so
    /// pressing it twice changes nothing.</summary>
    [HttpPost("{id:guid}/fill-catalogue")]
    public async Task<ActionResult> FillCatalogue(Guid id, CancellationToken ct)
    {
        try { return Ok(new { message = await _branches.FillCatalogueAsync(id, ct) }); }
        catch (AppException ex) { return BadRequest(new { message = ex.Message }); }
    }
}
