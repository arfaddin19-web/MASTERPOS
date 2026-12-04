using MasterPOS.Application.Accounting;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace MasterPOS.Api.Controllers;

[Authorize]
[ApiController]
[Route("api/reconciliation")]
public class ReconciliationController : ControllerBase
{
    private readonly IReconciliationService _reconciliations;

    public ReconciliationController(IReconciliationService reconciliations) => _reconciliations = reconciliations;

    [HttpGet]
    public async Task<ActionResult<IReadOnlyList<ReconciliationSavedDto>>> List([FromQuery] string kind, CancellationToken ct)
        => Ok(await _reconciliations.ListAsync(kind, ct));

    [HttpGet("{id:guid}")]
    public async Task<ActionResult<ReconciliationSavedDto>> Get([FromRoute] Guid id, CancellationToken ct)
        => Ok(await _reconciliations.GetAsync(id, ct));

    [HttpPost]
    public async Task<ActionResult<ReconciliationSavedDto>> Save([FromBody] ReconciliationSaveRequest request, CancellationToken ct)
        => Ok(await _reconciliations.SaveAsync(request, ct));

    [HttpDelete("{id:guid}")]
    public async Task<IActionResult> Delete([FromRoute] Guid id, CancellationToken ct)
    {
        await _reconciliations.DeleteAsync(id, ct);
        return NoContent();
    }
}