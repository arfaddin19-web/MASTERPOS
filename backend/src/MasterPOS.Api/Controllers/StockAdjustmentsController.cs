using MasterPOS.Application.Common;
using MasterPOS.Application.Inventory;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace MasterPOS.Api.Controllers;

/// <summary>Stock-count/adjustment vouchers — the count sheet for a warehouse
/// (all items, or just the products you picked), and posting the variances
/// found. Creating an adjustment *is* posting it.</summary>
[Authorize]
[ApiController]
[Route("api/inventory/adjustments")]
public class StockAdjustmentsController : ControllerBase
{
    private readonly IStockAdjustmentService _adjustments;

    public StockAdjustmentsController(IStockAdjustmentService adjustments) => _adjustments = adjustments;

    [HttpGet("next-number")]
    public async Task<ActionResult<NextStockAdjustmentNumberDto>> NextNumber([FromQuery] DateOnly date, CancellationToken ct)
    {
        try { return Ok(await _adjustments.GetNextNumberAsync(date, ct)); }
        catch (AppException ex) { return BadRequest(new { message = ex.Message }); }
    }

    [HttpGet("count-sheet")]
    public async Task<ActionResult<IReadOnlyList<StockAdjustmentCountDto>>> CountSheet(
        [FromQuery] Guid warehouseId, [FromQuery] string? productIds, CancellationToken ct)
    {
        try
        {
            IReadOnlyList<Guid>? requested = null;
            if (!string.IsNullOrWhiteSpace(productIds))
            {
                var parsed = productIds.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
                    .Select(Guid.Parse).ToList();
                requested = parsed;
            }
            return Ok(await _adjustments.GetCountSheetAsync(warehouseId, requested, ct));
        }
        catch (AppException ex) { return BadRequest(new { message = ex.Message }); }
    }

    [HttpPost]
    public async Task<ActionResult<StockAdjustmentDto>> Create(CreateStockAdjustmentRequest request, CancellationToken ct)
    {
        try
        {
            var created = await _adjustments.CreateAsync(request, ct);
            return CreatedAtAction(nameof(Get), new { id = created.Id }, created);
        }
        catch (AppException ex) { return BadRequest(new { message = ex.Message }); }
    }

    [HttpGet("{id:guid}")]
    public async Task<ActionResult<StockAdjustmentDto>> Get(Guid id, CancellationToken ct)
    {
        try { return Ok(await _adjustments.GetAsync(id, ct)); }
        catch (AppException ex) { return NotFound(new { message = ex.Message }); }
    }

    [HttpGet]
    public async Task<ActionResult<IReadOnlyList<StockAdjustmentDto>>> List(
        [FromQuery] string? status, [FromQuery] Guid? productId, [FromQuery] Guid? warehouseId, CancellationToken ct)
    {
        try { return Ok(await _adjustments.ListAsync(status, productId, warehouseId, ct)); }
        catch (AppException ex) { return BadRequest(new { message = ex.Message }); }
    }
}