using MasterPOS.Application.Common;
using MasterPOS.Application.Inventory;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace MasterPOS.Api.Controllers;

[Authorize]
[ApiController]
[Route("api/inventory/transfers")]
public class StockTransfersController : ControllerBase
{
    private readonly IStockTransferService _transfers;

    public StockTransfersController(IStockTransferService transfers) => _transfers = transfers;

    [HttpGet]
    public async Task<ActionResult<IReadOnlyList<StockTransferDto>>> List([FromQuery] string? status, CancellationToken ct)
    {
        try { return Ok(await _transfers.ListAsync(status, ct)); }
        catch (AppException ex) { return BadRequest(new { message = ex.Message }); }
    }

    [HttpGet("{id:guid}")]
    public async Task<ActionResult<StockTransferDto>> Get(Guid id, CancellationToken ct)
    {
        try { return Ok(await _transfers.GetAsync(id, ct)); }
        catch (AppException ex) { return NotFound(new { message = ex.Message }); }
    }

    [HttpGet("next-number")]
    public async Task<ActionResult<NextStockTransferNumberDto>> NextNumber([FromQuery] DateOnly? date, CancellationToken ct)
    {
        try { return Ok(await _transfers.GetNextNumberAsync(date ?? DateOnly.FromDateTime(DateTime.UtcNow), ct)); }
        catch (AppException ex) { return BadRequest(new { message = ex.Message }); }
    }

    [HttpPost]
    public async Task<ActionResult<StockTransferDto>> Create(CreateStockTransferRequest request, CancellationToken ct)
    {
        try { return Ok(await _transfers.CreateAsync(request, ct)); }
        catch (AppException ex) { return BadRequest(new { message = ex.Message }); }
    }

    [HttpPut("{id:guid}")]
    public async Task<ActionResult<StockTransferDto>> UpdateHeader(Guid id, UpdateStockTransferHeaderRequest request, CancellationToken ct)
    {
        try { return Ok(await _transfers.UpdateHeaderAsync(id, request, ct)); }
        catch (AppException ex) { return BadRequest(new { message = ex.Message }); }
    }

    [HttpPost("{id:guid}/lines")]
    public async Task<ActionResult<StockTransferDto>> AddLine(Guid id, AddStockTransferLineRequest request, CancellationToken ct)
    {
        try { return Ok(await _transfers.AddLineAsync(id, request, ct)); }
        catch (AppException ex) { return BadRequest(new { message = ex.Message }); }
    }

    [HttpPut("{id:guid}/lines/{lineId:guid}")]
    public async Task<ActionResult<StockTransferDto>> UpdateLine(Guid id, Guid lineId, UpdateStockTransferLineRequest request, CancellationToken ct)
    {
        try { return Ok(await _transfers.UpdateLineAsync(id, lineId, request, ct)); }
        catch (AppException ex) { return BadRequest(new { message = ex.Message }); }
    }

    [HttpDelete("{id:guid}/lines/{lineId:guid}")]
    public async Task<ActionResult<StockTransferDto>> RemoveLine(Guid id, Guid lineId, CancellationToken ct)
    {
        try { return Ok(await _transfers.RemoveLineAsync(id, lineId, ct)); }
        catch (AppException ex) { return BadRequest(new { message = ex.Message }); }
    }

    [HttpPost("{id:guid}/post")]
    public async Task<ActionResult<StockTransferDto>> Post(Guid id, CancellationToken ct)
    {
        try { return Ok(await _transfers.PostAsync(id, ct)); }
        catch (AppException ex) { return BadRequest(new { message = ex.Message }); }
    }

    [HttpPost("{id:guid}/confirm")]
    public async Task<ActionResult<StockTransferDto>> Confirm(Guid id, CancellationToken ct)
    {
        try { return Ok(await _transfers.ConfirmAsync(id, ct)); }
        catch (AppException ex) { return BadRequest(new { message = ex.Message }); }
    }

    [HttpPost("{id:guid}/cancel")]
    public async Task<ActionResult<StockTransferDto>> Cancel(Guid id, CancellationToken ct)
    {
        try { return Ok(await _transfers.CancelAsync(id, ct)); }
        catch (AppException ex) { return BadRequest(new { message = ex.Message }); }
    }
}