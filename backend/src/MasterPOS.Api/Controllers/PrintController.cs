using MasterPOS.Api.Printing;
using MasterPOS.Application.Printing;
using MasterPOS.Domain.Printing;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace MasterPOS.Api.Controllers;

public sealed class PrintRequest
{
    /// <summary>Installed printer name, or null / empty to use the Windows
    /// default printer.</summary>
    public string? Printer { get; set; }

    /// <summary>Plain-text slip, one line per logical printer row (44 columns
    /// for 80mm thermal). Everything here goes to the printer raw — no HTML,
    /// no entities.</summary>
    public string? Text { get; set; }

    /// <summary>Optional payment-QR payload (Fonepay dynamic pay URL / the
    /// like). When present the printer paints the QR as a raster image at the
    /// foot of the slip so the customer can scan it off the paper.</summary>
    public string? QrPayload { get; set; }

    public int Copies { get; set; } = 1;

    public bool Cut { get; set; } = true;
}

[Authorize]
[ApiController]
[Route("api/print")]
public sealed class PrintController(IPrintJobService queue, IPrintDispatcher dispatch) : ControllerBase
{
    /// <summary>Persists a raw-text slip for direct printing on the requested
    /// (or default) printer. Printer resolution is the injected
    /// <see cref="IPrintDispatcher"/>: OnPrem validates the name against this
    /// machine's installed printers immediately so a bad name or a machine
    /// with no default printer errors right here instead of silently
    /// dropping the paper later; Cloud stores the request unvalidated for the
    /// Phase 3 shop-side agent (no Win32 — print-free cloud API, roadmap
    /// Phase 2). Either way the row then lives in SQL Server until the
    /// worker delivers it — a restart never eats it.</summary>
    [HttpPost]
    public async Task<ActionResult<object>> Submit(PrintRequest request, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(request.Text))
            return BadRequest(new { message = "Print request needs slip text." });

        string resolved;
        try
        {
            resolved = dispatch.ResolvePrinter(request.Printer);
        }
        catch (InvalidOperationException ex)
        {
            return BadRequest(new { message = ex.Message });
        }

        await queue.EnqueueAsync(new PendingPrintJob
        {
            Printer = resolved,
            DocName = $"MasterPOS Slip {DateTime.Now:HH:mm:ss}",
            Text = request.Text,
            QrPayload = string.IsNullOrWhiteSpace(request.QrPayload) ? null : request.QrPayload,
            Copies = Math.Clamp(request.Copies, 1, 5),
            Cut = request.Cut,
        }, ct);

        return Ok(new { queued = true, printer = resolved });
    }

    /// <summary>Every locally installed / user-connected printer, plus the
    /// current Windows default — the frontend can offer a printer picker
    /// without ever touching Win32 itself. Cloud returns an empty list: this
    /// host has no printers and none may be enumerated (print-free).</summary>
    [HttpGet("printers")]
    public ActionResult<object> Printers()
    {
        var (defaultPrinter, printers) = dispatch.LocalPrinters();
        return Ok(new { defaultPrinter, printers });
    }
}