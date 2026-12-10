using MasterPOS.Api.Web;
using MasterPOS.Application.Common;
using MasterPOS.Application.Web;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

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

    [HttpPost("orders")]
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
