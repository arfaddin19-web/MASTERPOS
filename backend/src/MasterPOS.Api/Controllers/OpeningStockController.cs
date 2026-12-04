using MasterPOS.Application.Common;
using MasterPOS.Application.Inventory;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace MasterPOS.Api.Controllers;

[Authorize]
[ApiController]
[Route("api/inventory/opening-stock")]
public class OpeningStockController : ControllerBase
{
    private readonly IOpeningStockService _openingStock;

    public OpeningStockController(IOpeningStockService openingStock) => _openingStock = openingStock;

    [HttpGet("next-number")]
    public async Task<ActionResult<NextOpeningStockNumberDto>> GetNextNumber([FromQuery] DateOnly date, CancellationToken ct)
        => Ok(await _openingStock.GetNextNumberAsync(date, ct));

    [HttpGet("carry-forward")]
    public async Task<ActionResult<CarryForwardPreviewDto>> CarryForward([FromQuery] Guid warehouseId, [FromQuery] DateOnly date, CancellationToken ct)
    {
        try { return Ok(await _openingStock.GetCarryForwardAsync(warehouseId, date, ct)); }
        catch (AppException ex) { return BadRequest(new { message = ex.Message }); }
    }

    [HttpGet]
    public async Task<ActionResult<IReadOnlyList<OpeningStockDto>>> List(CancellationToken ct)
        => Ok(await _openingStock.ListAsync(ct));

    [HttpGet("{id:guid}")]
    public async Task<ActionResult<OpeningStockDto>> Get(Guid id, CancellationToken ct)
    {
        try { return Ok(await _openingStock.GetAsync(id, ct)); }
        catch (AppException ex) { return NotFound(new { message = ex.Message }); }
    }

    [HttpPost]
    public async Task<ActionResult<OpeningStockDto>> Create(CreateOpeningStockRequest request, CancellationToken ct)
    {
        try { return Ok(await _openingStock.CreateAsync(request, ct)); }
        catch (AppException ex) { return BadRequest(new { message = ex.Message }); }
    }

    [HttpPost("carry-forward")]
    public async Task<ActionResult<OpeningStockDto>> CreateDraft(CreateOpeningStockRequest request, CancellationToken ct)
    {
        try { return Ok(await _openingStock.CreateDraftAsync(request, ct)); }
        catch (AppException ex) { return BadRequest(new { message = ex.Message }); }
    }

    [HttpPut("{id:guid}")]
    public async Task<ActionResult<OpeningStockDto>> Update(Guid id, CreateOpeningStockRequest request, CancellationToken ct)
    {
        try { return Ok(await _openingStock.UpdateAsync(id, request, ct)); }
        catch (AppException ex) { return BadRequest(new { message = ex.Message }); }
    }

    [HttpPost("{id:guid}/post")]
    public async Task<ActionResult<OpeningStockDto>> Post(Guid id, CancellationToken ct)
    {
        try { return Ok(await _openingStock.PostAsync(id, ct)); }
        catch (AppException ex) { return BadRequest(new { message = ex.Message }); }
    }
}