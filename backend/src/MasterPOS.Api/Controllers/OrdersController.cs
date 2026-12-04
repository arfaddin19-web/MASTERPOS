using MasterPOS.Application.Common;
using MasterPOS.Application.Sales;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace MasterPOS.Api.Controllers;

[Authorize]
[ApiController]
[Route("api/sales/orders")]
public class OrdersController : ControllerBase
{
    private readonly IOrderService _orders;

    public OrdersController(IOrderService orders) => _orders = orders;

    [HttpGet]
    public async Task<ActionResult<IReadOnlyList<OrderDto>>> ListOpen(CancellationToken ct)
        => Ok(await _orders.ListOpenAsync(ct));

    [HttpGet("{id:guid}")]
    public async Task<ActionResult<OrderDto>> Get(Guid id, CancellationToken ct)
    {
        try { return Ok(await _orders.GetAsync(id, ct)); }
        catch (AppException ex) { return NotFound(new { message = ex.Message }); }
    }

    [HttpPost]
    public async Task<ActionResult<OrderDto>> Create(CreateOrderRequest request, CancellationToken ct)
    {
        try { return Ok(await _orders.CreateAsync(request, ct)); }
        catch (AppException ex) { return BadRequest(new { message = ex.Message }); }
    }

    [HttpPost("{id:guid}/lines")]
    public async Task<ActionResult<OrderDto>> AddLine(Guid id, AddOrderLineRequest request, CancellationToken ct)
    {
        try { return Ok(await _orders.AddLineAsync(id, request, ct)); }
        catch (AppException ex) { return BadRequest(new { message = ex.Message }); }
    }

    [HttpPut("{id:guid}/lines/{lineId:guid}")]
    public async Task<ActionResult<OrderDto>> UpdateLine(Guid id, Guid lineId, UpdateOrderLineRequest request, CancellationToken ct)
    {
        try { return Ok(await _orders.UpdateLineAsync(id, lineId, request, ct)); }
        catch (AppException ex) { return BadRequest(new { message = ex.Message }); }
    }

    [HttpDelete("{id:guid}/lines/{lineId:guid}")]
    public async Task<ActionResult<OrderDto>> RemoveLine(Guid id, Guid lineId, [FromBody] RemoveLineRequest request, CancellationToken ct)
    {
        try { return Ok(await _orders.RemoveLineAsync(id, lineId, request, ct)); }
        catch (AppException ex) { return BadRequest(new { message = ex.Message }); }
    }

    [HttpPut("{id:guid}/note")]
    public async Task<ActionResult<OrderDto>> UpdateNote(Guid id, UpdateOrderNoteRequest request, CancellationToken ct)
    {
        try { return Ok(await _orders.UpdateNoteAsync(id, request, ct)); }
        catch (AppException ex) { return BadRequest(new { message = ex.Message }); }
    }

    [HttpPost("{id:guid}/discount/offer")]
    public async Task<ActionResult<OrderDto>> ApplyDiscountOffer(Guid id, ApplyDiscountOfferRequest request, CancellationToken ct)
    {
        try { return Ok(await _orders.ApplyDiscountOfferAsync(id, request, ct)); }
        catch (AppException ex) { return BadRequest(new { message = ex.Message }); }
    }

    [HttpPost("{id:guid}/discount/manual")]
    public async Task<ActionResult<OrderDto>> ApplyManualDiscount(Guid id, ApplyManualDiscountRequest request, CancellationToken ct)
    {
        try { return Ok(await _orders.ApplyManualDiscountAsync(id, request, ct)); }
        catch (AppException ex) { return BadRequest(new { message = ex.Message }); }
    }

    [HttpDelete("{id:guid}/discount")]
    public async Task<ActionResult<OrderDto>> ClearDiscount(Guid id, CancellationToken ct)
    {
        try { return Ok(await _orders.ClearDiscountAsync(id, ct)); }
        catch (AppException ex) { return BadRequest(new { message = ex.Message }); }
    }

    [HttpPost("{id:guid}/kot")]
    public async Task<ActionResult<IReadOnlyList<KotPrintResultDto>>> PrintKot(Guid id, CancellationToken ct)
    {
        try { return Ok(await _orders.PrintKotAsync(id, ct)); }
        catch (AppException ex) { return BadRequest(new { message = ex.Message }); }
    }

    [HttpPost("{id:guid}/kot/reprint")]
    public async Task<ActionResult<IReadOnlyList<KotPrintResultDto>>> ReprintKot(Guid id, CancellationToken ct)
    {
        try { return Ok(await _orders.ReprintKotAsync(id, ct)); }
        catch (AppException ex) { return BadRequest(new { message = ex.Message }); }
    }

    [HttpGet("{id:guid}/kot-tickets")]
    public async Task<ActionResult<IReadOnlyList<KotTicketDto>>> ListKotTickets(Guid id, CancellationToken ct)
    {
        try { return Ok(await _orders.ListKotTicketsAsync(id, ct)); }
        catch (AppException ex) { return NotFound(new { message = ex.Message }); }
    }

    [HttpPost("{id:guid}/payments")]
    public async Task<ActionResult<OrderDto>> AddPayment(Guid id, AddPaymentRequest request, CancellationToken ct)
    {
        try { return Ok(await _orders.AddPaymentAsync(id, request, ct)); }
        catch (AppException ex) { return BadRequest(new { message = ex.Message }); }
    }

    [HttpGet("bill-serial-state")]
    public async Task<ActionResult<BillSerialStateDto>> GetBillSerialState(CancellationToken ct)
        => Ok(await _orders.GetBillSerialStateAsync(ct));

    [HttpPost("{id:guid}/register-invoice-print")]
    public async Task<ActionResult<int>> RegisterInvoicePrint(Guid id, CancellationToken ct)
    {
        try { return Ok(await _orders.RegisterInvoicePrintAsync(id, ct)); }
        catch (AppException ex) { return BadRequest(new { message = ex.Message }); }
    }

    [HttpPost("{id:guid}/close-bill")]
    public async Task<ActionResult<OrderDto>> CloseBill(Guid id, CloseBillRequest request, CancellationToken ct)
    {
        try { return Ok(await _orders.CloseBillAsync(id, request, ct)); }
        catch (AppException ex) { return BadRequest(new { message = ex.Message }); }
    }

    [HttpDelete("{id:guid}/payments/{paymentId:guid}")]
    public async Task<ActionResult<OrderDto>> RemovePayment(Guid id, Guid paymentId, CancellationToken ct)
    {
        try { return Ok(await _orders.RemovePaymentAsync(id, paymentId, ct)); }
        catch (AppException ex) { return BadRequest(new { message = ex.Message }); }
    }

    [HttpPost("{id:guid}/hold")]
    public async Task<ActionResult<OrderDto>> Hold(Guid id, CancellationToken ct)
    {
        try { return Ok(await _orders.HoldAsync(id, ct)); }
        catch (AppException ex) { return BadRequest(new { message = ex.Message }); }
    }

    [HttpPost("{id:guid}/resume")]
    public async Task<ActionResult<OrderDto>> Resume(Guid id, CancellationToken ct)
    {
        try { return Ok(await _orders.ResumeAsync(id, ct)); }
        catch (AppException ex) { return BadRequest(new { message = ex.Message }); }
    }

    [HttpPost("{id:guid}/cancel")]
    public async Task<ActionResult<OrderDto>> Cancel(Guid id, [FromBody] CancelOrderRequest request, CancellationToken ct)
    {
        try { return Ok(await _orders.CancelAsync(id, request, ct)); }
        catch (AppException ex) { return BadRequest(new { message = ex.Message }); }
    }

    [HttpPost("{id:guid}/transfer")]
    public async Task<ActionResult<OrderDto>> Transfer(Guid id, TransferOrderRequest request, CancellationToken ct)
    {
        try { return Ok(await _orders.TransferTableAsync(id, request, ct)); }
        catch (AppException ex) { return BadRequest(new { message = ex.Message }); }
    }

    [HttpPost("{id:guid}/merge")]
    public async Task<ActionResult<OrderDto>> Merge(Guid id, MergeOrderRequest request, CancellationToken ct)
    {
        try { return Ok(await _orders.MergeAsync(id, request, ct)); }
        catch (AppException ex) { return BadRequest(new { message = ex.Message }); }
    }

    [HttpPost("{id:guid}/split")]
    public async Task<ActionResult<OrderDto>> Split(Guid id, SplitOrderRequest request, CancellationToken ct)
    {
        try { return Ok(await _orders.SplitAsync(id, request, ct)); }
        catch (AppException ex) { return BadRequest(new { message = ex.Message }); }
    }
}
