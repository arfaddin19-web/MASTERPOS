using MasterPOS.Application.Common;
using MasterPOS.Application.Sales;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace MasterPOS.Api.Controllers;

/// <summary>Per-terminal cashier sessions (Session End on the billing floor).
/// A session opens with a counted float, runs against the ledger in real time,
/// and closes against the cashier's physical count — expected cash is always
/// recomputed from the books, so the variance is the drawer audit.</summary>
[Authorize]
[ApiController]
[Route("api/pos-sessions")]
public class PosSessionsController : ControllerBase
{
    private readonly IPosSessionService _sessions;

    public PosSessionsController(IPosSessionService sessions) => _sessions = sessions;

    /// <summary>Open a session on a terminal, recording the counted float.</summary>
    [HttpPost("open")]
    public async Task<ActionResult<PosSessionSummaryDto>> Open(OpenSessionRequest request, CancellationToken ct)
    {
        try { return Ok(await _sessions.OpenAsync(request, ct)); }
        catch (AppException ex) { return BadRequest(new { message = ex.Message }); }
    }

    /// <summary>Every terminal that currently has an open session.</summary>
    [HttpGet("open")]
    public async Task<ActionResult<IReadOnlyList<OpenSessionListDto>>> ListOpen(CancellationToken ct)
        => Ok(await _sessions.ListOpenAsync(ct));

    /// <summary>Live expect-cash recap for one terminal's open session — null
    /// when the terminal has no open session.</summary>
    [HttpGet("summary")]
    public async Task<ActionResult<PosSessionSummaryDto?>> Summary([FromQuery] string terminalName, CancellationToken ct)
        => Ok(await _sessions.GetSummaryAsync(terminalName, ct));

    /// <summary>Close the session against the cashier's declared count.</summary>
    [HttpPost("{id:guid}/close")]
    public async Task<ActionResult<ClosedSessionDto>> Close(Guid id, CloseSessionRequest request, CancellationToken ct)
    {
        try { return Ok(await _sessions.CloseAsync(id, request, ct)); }
        catch (AppException ex) { return BadRequest(new { message = ex.Message }); }
    }

    /// <summary>Reopen a closed session (mistaken close, forgot float, …).</summary>
    [HttpPost("{id:guid}/reopen")]
    public async Task<ActionResult<ClosedSessionDto>> Reopen(Guid id, CancellationToken ct)
    {
        try { return Ok(await _sessions.ReopenAsync(id, ct)); }
        catch (AppException ex) { return BadRequest(new { message = ex.Message }); }
    }
}