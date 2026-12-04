using MasterPOS.Application.Inventory;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace MasterPOS.Api.Controllers;

/// <summary>The Stock Register / Item Ledger, Stock Balances, Stock Summary
/// and Reorder Suggestions. Read-only: every endpoint queries the stock
/// ledger and this controller writes nothing.</summary>
[Authorize]
[ApiController]
[Route("api/inventory/reports")]
public class StockReportsController : ControllerBase
{
    private readonly IStockReportService _reports;

    public StockReportsController(IStockReportService reports)
    {
        _reports = reports;
    }

    [HttpGet("ledger")]
    public async Task<ActionResult<IReadOnlyList<StockLedgerEntryDto>>> Ledger(
        [FromQuery] Guid? productId, [FromQuery] Guid? warehouseId,
        [FromQuery] DateOnly? fromDate, [FromQuery] DateOnly? toDate, CancellationToken ct)
        => Ok(await _reports.GetLedgerAsync(productId, warehouseId, fromDate, toDate, ct));

    [HttpGet("balances")]
    public async Task<ActionResult<IReadOnlyList<StockBalanceDto>>> Balances([FromQuery] Guid? warehouseId, CancellationToken ct)
        => Ok(await _reports.GetBalancesAsync(warehouseId, ct));

    [HttpGet("stock-summary")]
    public async Task<ActionResult<IReadOnlyList<StockSummaryRowDto>>> StockSummary(
        [FromQuery] DateOnly fromDate, [FromQuery] DateOnly toDate,
        [FromQuery] Guid? warehouseId, [FromQuery] Guid? productId, CancellationToken ct)
        => Ok(await _reports.GetStockSummaryAsync(fromDate, toDate, warehouseId, productId, ct));

    [HttpGet("reorder-suggestions")]
    public async Task<ActionResult<IReadOnlyList<ReorderSuggestionDto>>> ReorderSuggestions(CancellationToken ct)
        => Ok(await _reports.GetReorderSuggestionsAsync(ct));
}
