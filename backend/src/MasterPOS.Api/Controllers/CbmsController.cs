using MasterPOS.Application.Common;
using MasterPOS.Application.Utility;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace MasterPOS.Api.Controllers;

/// <summary>Manual CBMS (IRD e-billing) retry surface. Every closed sale bill
/// and posted credit note pushes to the IRD automatically when the CFBMS
/// setting is on; a failed push leaves a sync-error string on the row and
/// these endpoints let the operator re-push without re-keying anything.</summary>
[Authorize]
[ApiController]
[Route("api/cbms")]
public class CbmsController : ControllerBase
{
    private readonly ICbmsService _cbms;

    public CbmsController(ICbmsService cbms) => _cbms = cbms;

    [HttpPost("bill/{orderId:guid}/retry")]
    public async Task<ActionResult<CbmsSyncResultDto>> RetryBill(Guid orderId, CancellationToken ct)
    {
        try { return Ok(await _cbms.RetrySaleBillAsync(orderId, ct)); }
        catch (AppException ex) { return BadRequest(new { message = ex.Message }); }
    }

    [HttpPost("return/{returnId:guid}/retry")]
    public async Task<ActionResult<CbmsSyncResultDto>> RetryReturn(Guid returnId, CancellationToken ct)
    {
        try { return Ok(await _cbms.RetryCreditNoteAsync(returnId, ct)); }
        catch (AppException ex) { return BadRequest(new { message = ex.Message }); }
    }
}