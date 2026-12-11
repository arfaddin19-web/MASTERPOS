using MasterPOS.Api.Web;
using MasterPOS.Application.Common;
using MasterPOS.Application.Web;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using QRCoder;

namespace MasterPOS.Api.Controllers;

/// <summary>
/// The public website's routes — the only anonymous, write-capable surface in
/// the app.
///
/// <c>GET  /api/web/menu</c>                the published menu (read-only)
/// <c>GET  /api/web/products/{id}/image</c>  one published dish's picture
/// <c>POST /api/web/orders</c>               place one order (guest checkout, cash later)
///
/// Guarding, in layers, because "public" and "can write to the POS" is the
/// most dangerous combination in the product:
///
///  1. <c>WebOrders:Enabled</c> is false by default → 404 on both routes, so
///     an install that never asked for website ordering exposes nothing;
///  2. the order route checks the shared site key (constant time) → 401;
///  3. <c>[EnableRateLimiting("weborders")]</c> caps orders per client IP;
///  4. the ingest service validates the shape, prices and publication state of
///     every line server-side (a site can lie about anything it sends).
///
/// <c>[AllowAnonymous]</c> is documentation, not a bypass — there is no global
/// fallback policy (Program.cs has none), and the site has no user to log in
/// as. The global <c>WebTokenGuardFilter</c> only constrains <c>typ=web</c>
/// JWTs, which this route never sees.
/// </summary>
[ApiController]
[AllowAnonymous]
[Route("api/web")]
public class WebOrdersController : ControllerBase
{
    private readonly WebOrderOptions _options;
    private readonly WebOrderIngestService _ingest;

    public WebOrdersController(WebOrderOptions options, WebOrderIngestService ingest)
    {
        _options = options;
        _ingest = ingest;
    }

    /// <summary>Published items only. No site key: a menu is public content
    /// (the same dishes are on the sign outside), and it is what lets the site
    /// stay in sync with POS prices without anyone editing HTML.</summary>
    [HttpGet("menu")]
    [ProducesResponseType(typeof(IReadOnlyList<WebMenuItemDto>), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<ActionResult<IReadOnlyList<WebMenuItemDto>>> Menu(CancellationToken ct)
    {
        if (!_options.Enabled)
            return NotFound(new { message = "Online ordering is not enabled on this server." });

        try
        {
            return Ok(await _ingest.GetMenuAsync(ct));
        }
        catch (AppException ex)
        {
            // Tenant/branch problems (ambiguous company, no branch) are
            // operator-facing, not crashes: a 500 here would look like a dead
            // server to the website, which then tells its visitors to call.
            return BadRequest(new { message = ex.Message });
        }
    }

    /// <summary>One published dish's picture, streamed from disk — the photo
    /// the operator uploaded in the product master, so a dish is edited once
    /// and both the POS and the website show it.
    ///
    /// Not rate limited on purpose: a menu page fires one request per row and
    /// the "weborders" policy is sized for ORDERS (20/5 min), so sharing it
    /// would blank the thumbnails after the second visit. Every unauthorised
    /// case answers 404 instead: item unpublished, no picture, file gone.</summary>
    [HttpGet("products/{id:guid}/image")]
    [ProducesResponseType(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<IActionResult> Image(Guid id, CancellationToken ct)
    {
        if (!_options.Enabled)
            return NotFound(new { message = "Online ordering is not enabled on this server." });

        var image = await _ingest.GetPublishedImageAsync(id, ct);
        if (image is null)
            return NotFound(new { message = "This item has no picture." });

        // Published photos are public content; an hour of cache stops an
        // 18-dish menu re-reading the same files on every page view.
        Response.Headers["Cache-Control"] = "public, max-age=3600";
        return PhysicalFile(image.FullPath, image.ContentType);
    }

    [HttpGet("orders/{code}/payment/qr.png")]
    [ProducesResponseType(typeof(FileContentResult), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<IActionResult> PaymentQr(string code, string? reference, CancellationToken ct)
    {
        if (!_options.Enabled)
            return NotFound();

        var payload = await _ingest.GetQrPayloadAsync(code, reference, ct);
        if (payload is null)
            return NotFound();

        // Rendered from the STORED payload: asking the provider again would
        // mint a second reference that nothing is polling.
        using var generator = new QRCodeGenerator();
        using var data = generator.CreateQrCode(payload, QRCodeGenerator.ECCLevel.Q);
        var png = new PngByteQRCode(data).GetGraphic(12);

        Response.Headers["Cache-Control"] = "no-store";
        return File(png, "image/png");
    }

    /// <summary>Where the customer is: everything the confirmation and the
    /// tracking page show, reachable only by the order's own 22-character
    /// code (never by OrderId — see WebOrder.TrackingCode).</summary>
    [HttpGet("orders/{code}")]
    [ProducesResponseType(typeof(OrderTrackingDto), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<ActionResult<OrderTrackingDto>> Track(string code, CancellationToken ct)
    {
        if (!_options.Enabled)
            return NotFound(new { message = "Online ordering is not enabled on this server." });

        try
        {
            return Ok(await _ingest.GetTrackingAsync(code, ct));
        }
        catch (AppException ex)
        {
            // A wrong code is a normal customer mistake, not a crash.
            return NotFound(new { message = ex.Message });
        }
    }

    /// <summary>Starts an online payment (Fonepay QR / eSewa page) for an
    /// order that chose one of them at checkout. Site-key gated like the order
    /// route, because this MOVES MONEY for an existing bill.</summary>
    [HttpPost("orders/{code}/payment")]
    [EnableRateLimiting("weborders")]
    [ProducesResponseType(typeof(StartPaymentResponse), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    public async Task<ActionResult<StartPaymentResponse>> StartPayment(string code, StartPaymentRequest request, CancellationToken ct)
    {
        if (!_options.Enabled)
            return NotFound(new { message = "Online ordering is not enabled on this server." });
        if (request is null || !_options.KeyMatches(request.SiteKey))
            return Unauthorized(new { message = "This site is not connected to the kitchen." });

        try
        {
            return Ok(await _ingest.StartPaymentAsync(code, request, ct));
        }
        catch (AppException ex)
        {
            return BadRequest(new { message = ex.Message });
        }
    }

    /// <summary>Polls one attempt. Idempotent — once paid, every later poll
    /// answers from our own row, and the money is recorded exactly once.
    /// On its own rate-limit budget (see the "webpoll" policy): the checkout
    /// polls every 5s, far faster than any order window allows.</summary>
    [HttpPost("orders/{code}/payment/status")]
    [EnableRateLimiting("webpoll")]
    [ProducesResponseType(typeof(CheckPaymentResponse), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    public async Task<ActionResult<CheckPaymentResponse>> PaymentStatus(string code, CheckPaymentRequest request, CancellationToken ct)
    {
        if (!_options.Enabled)
            return NotFound(new { message = "Online ordering is not enabled on this server." });
        if (request is null || !_options.KeyMatches(request.SiteKey))
            return Unauthorized(new { message = "This site is not connected to the kitchen." });

        try
        {
            return Ok(await _ingest.CheckPaymentAsync(code, request, ct));
        }
        catch (AppException ex)
        {
            return BadRequest(new { message = ex.Message });
        }
    }

    /// <summary>Everything the checkout renders before the customer picks:
    /// delivery areas (with the shop's charges) and the payment methods it
    /// actually accepts. Public, like the menu — it is the shop's own
    /// pricing, and hiding it would just make the checkout lie.</summary>
    [HttpGet("checkout-options")]
    [ProducesResponseType(typeof(CheckoutOptionsDto), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<ActionResult<CheckoutOptionsDto>> CheckoutOptions(CancellationToken ct)
    {
        if (!_options.Enabled)
            return NotFound(new { message = "Online ordering is not enabled on this server." });

        try
        {
            return Ok(await _ingest.GetCheckoutOptionsAsync(ct));
        }
        catch (AppException ex)
        {
            return BadRequest(new { message = ex.Message });
        }
    }

    [HttpPost("orders")]
    // The doc comment at the top of this class has always promised this
    // attribute — it was never on the action, so the order route ran
    // UNLIMITED (found while adding the payment routes). Orders move money
    // and write to the POS; they get the same per-IP window as everything
    // else here.
    [EnableRateLimiting("weborders")]
    [ProducesResponseType(typeof(CreateWebOrderResponse), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    public async Task<ActionResult<CreateWebOrderResponse>> Create(CreateWebOrderRequest request, CancellationToken ct)
    {
        if (!_options.Enabled)
            return NotFound(new { message = "Online ordering is not enabled on this server." });

        if (request is null || !_options.KeyMatches(request.SiteKey))
            return Unauthorized(new { message = "This site is not connected to the kitchen." });

        try
        {
            return Ok(await _ingest.PlaceAsync(request, ct));
        }
        catch (AppException ex)
        {
            // Every customer-fixable problem lands here (empty basket, item no
            // longer published, business day closed, no branch) — one shape:
            // { message }.
            return BadRequest(new { message = ex.Message });
        }
    }
}
