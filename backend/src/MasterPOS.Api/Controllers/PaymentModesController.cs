using MasterPOS.Application.Common;
using MasterPOS.Application.Utility;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace MasterPOS.Api.Controllers;

[Authorize]
[ApiController]
[Route("api/utility/payment-modes")]
public class PaymentModesController : ControllerBase
{
    private readonly IPaymentModeSettingService _modes;
    private readonly IFonepayQrService _fonepayQr;
    private readonly IEsewaQrService _esewaQr;

    public PaymentModesController(IPaymentModeSettingService modes, IFonepayQrService fonepayQr, IEsewaQrService esewaQr)
    {
        _modes = modes;
        _fonepayQr = fonepayQr;
        _esewaQr = esewaQr;
    }

    [HttpGet]
    public async Task<ActionResult<IReadOnlyList<PaymentModeSettingDto>>> List(CancellationToken ct)
        => Ok(await _modes.ListAsync(ct));

    [HttpPatch("{code}")]
    public async Task<ActionResult<PaymentModeSettingDto>> SetEnabled(string code, SetPaymentModeEnabledRequest request, CancellationToken ct)
    {
        try { return Ok(await _modes.SetEnabledAsync(code, request, ct)); }
        catch (AppException ex) { return NotFound(new { message = ex.Message }); }
    }

    [HttpPost]
    public async Task<ActionResult<PaymentModeSettingDto>> Create([FromBody] CreatePaymentModeRequest request, CancellationToken ct)
    {
        try { return Ok(await _modes.CreateAsync(request.Code, ct)); }
        catch (AppException ex) { return BadRequest(new { message = ex.Message }); }
    }

    [HttpDelete("{code}")]
    public async Task<IActionResult> Delete(string code, CancellationToken ct)
    {
        try { await _modes.DeleteAsync(code, ct); return NoContent(); }
        catch (AppException ex) { return BadRequest(new { message = ex.Message }); }
    }

    [HttpPut("{code}/account")]
    public async Task<ActionResult<PaymentModeSettingDto>> SetAccount(string code, SetPaymentModeAccountRequest request, CancellationToken ct)
    {
        try { return Ok(await _modes.SetAccountAsync(code, request, ct)); }
        catch (AppException ex) { return BadRequest(new { message = ex.Message }); }
    }

    [HttpPut("{code}/qr")]
    public async Task<ActionResult<PaymentModeSettingDto>> UpdateQr(string code, UpdatePaymentModeQrRequest request, CancellationToken ct)
    {
        try { return Ok(await _modes.UpdateQrAsync(code, request, ct)); }
        catch (AppException ex) { return NotFound(new { message = ex.Message }); }
    }

    [HttpPost("fonepay/qr")]
    public async Task<ActionResult<FonepayQrCreatedDto>> GenerateFonepayQr([FromBody] GenerateFonepayQrRequest request, CancellationToken ct)
    {
        try
        {
            if (request.Amount <= 0)
                return BadRequest(new { message = "Amount must be greater than zero." });
            var created = await _fonepayQr.CreateAsync(request.Amount, request.Reference, ct);
            return Ok(new FonepayQrCreatedDto(created.Prn, created.QrPayload));
        }
        catch (AppException ex) { return BadRequest(new { message = ex.Message }); }
    }

    [HttpPost("fonepay/qr/status")]
    public async Task<ActionResult<FonepayQrStatusDto>> CheckFonepayQrStatus([FromBody] CheckFonepayQrRequest request, CancellationToken ct)
    {
        try
        {
            if (string.IsNullOrWhiteSpace(request.Prn))
                return BadRequest(new { message = "PRN is required." });
            var status = await _fonepayQr.CheckStatusAsync(request.Prn.Trim(), ct);
            return Ok(new FonepayQrStatusDto(status.Paid, status.Detail, status.Scanned));
        }
        catch (AppException ex) { return BadRequest(new { message = ex.Message }); }
    }

    [HttpPost("esewa/qr")]
    public async Task<ActionResult<EsewaQrCreatedDto>> GenerateEsewaQr([FromBody] GenerateEsewaQrRequest request, CancellationToken ct)
    {
        try
        {
            if (request.Amount <= 0)
                return BadRequest(new { message = "Amount must be greater than zero." });
            var created = await _esewaQr.CreateAsync(request.Amount, request.Reference, ct);
            return Ok(new EsewaQrCreatedDto(created.BookingId, created.CorrelationId, created.QrPayload));
        }
        catch (AppException ex) { return BadRequest(new { message = ex.Message }); }
    }

    [HttpPost("esewa/qr/status")]
    public async Task<ActionResult<EsewaQrStatusDto>> CheckEsewaQrStatus([FromBody] CheckEsewaQrRequest request, CancellationToken ct)
    {
        try
        {
            if (string.IsNullOrWhiteSpace(request.BookingId))
                return BadRequest(new { message = "Booking ID is required." });
            if (string.IsNullOrWhiteSpace(request.CorrelationId))
                return BadRequest(new { message = "Correlation ID is required." });
            var status = await _esewaQr.CheckStatusAsync(request.BookingId.Trim(), request.CorrelationId.Trim(), ct);
            return Ok(new EsewaQrStatusDto(status.Paid, status.Detail));
        }
        catch (AppException ex) { return BadRequest(new { message = ex.Message }); }
    }
}
