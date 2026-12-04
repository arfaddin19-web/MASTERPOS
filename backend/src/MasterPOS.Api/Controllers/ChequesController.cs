using MasterPOS.Application.Accounting;
using MasterPOS.Application.Common;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace MasterPOS.Api.Controllers;

[Authorize]
[ApiController]
[Route("api/accounting/cheques")]
public class ChequesController : ControllerBase
{
    private readonly IChequeDepositService _cheques;

    public ChequesController(IChequeDepositService cheques) => _cheques = cheques;

    [HttpGet("outstanding")]
    public async Task<ActionResult<IReadOnlyList<OutstandingChequeDto>>> ListOutstanding(CancellationToken ct)
        => Ok(await _cheques.ListOutstandingAsync(ct));

    [HttpGet("deposited")]
    public async Task<ActionResult<IReadOnlyList<OutstandingChequeDto>>> ListDeposited(CancellationToken ct)
        => Ok(await _cheques.ListDepositedAsync(ct));

    [HttpPost("{chequeId:guid}/deposit")]
    public async Task<ActionResult<OutstandingChequeDto>> Deposit(Guid chequeId, [FromQuery] string source, CancellationToken ct)
    {
        try { return Ok(await _cheques.DepositAsync(chequeId, source, ct)); }
        catch (AppException ex) { return BadRequest(new { message = ex.Message }); }
    }

    [HttpGet("cleared")]
    public async Task<ActionResult<IReadOnlyList<OutstandingChequeDto>>> ListCleared(CancellationToken ct)
        => Ok(await _cheques.ListClearedAsync(ct));

    [HttpPost("{chequeId:guid}/clear")]
    public async Task<ActionResult<OutstandingChequeDto>> Clear(Guid chequeId, [FromQuery] string source, CancellationToken ct)
    {
        try { return Ok(await _cheques.ClearAsync(chequeId, source, ct)); }
        catch (AppException ex) { return BadRequest(new { message = ex.Message }); }
    }
}