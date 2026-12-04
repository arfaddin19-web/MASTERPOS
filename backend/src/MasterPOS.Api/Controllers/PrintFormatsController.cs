using MasterPOS.Application.Common;
using MasterPOS.Application.Settings;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace MasterPOS.Api.Controllers;

[Authorize]
[ApiController]
[Route("api/settings/print-formats")]
public class PrintFormatsController : ControllerBase
{
    private readonly IPrintFormatService _printFormats;

    public PrintFormatsController(IPrintFormatService printFormats) => _printFormats = printFormats;

    [HttpGet]
    public async Task<ActionResult<IReadOnlyList<PrintFormatSettingDto>>> Get(CancellationToken ct)
        => Ok(await _printFormats.GetAsync(ct));

    [HttpPut]
    public async Task<ActionResult<IReadOnlyList<PrintFormatSettingDto>>> Update(
        [FromBody] List<UpsertPrintFormatRequest> request, CancellationToken ct)
    {
        try { return Ok(await _printFormats.UpdateAsync(request, ct)); }
        catch (AppException ex) { return BadRequest(new { message = ex.Message }); }
    }
}