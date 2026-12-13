using MasterPOS.Api.Licensing;
using MasterPOS.Application.Auth;
using MasterPOS.Application.Common;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;

namespace MasterPOS.Api.Controllers;

[ApiController]
[Route("api/auth")]
public class AuthController : ControllerBase
{
    private readonly IAuthService _authService;
    private readonly IPasswordResetService _passwordReset;
    private readonly LicenseService _licenseService;
    private readonly ILogger<AuthController> _logger;

    public AuthController(
        IAuthService authService,
        IPasswordResetService passwordReset,
        LicenseService licenseService,
        ILogger<AuthController> logger)
    {
        _authService = authService;
        _passwordReset = passwordReset;
        _licenseService = licenseService;
        _logger = logger;
    }

    [EnableRateLimiting("auth")]
    [HttpPost("login")]
    public async Task<ActionResult<LoginResponse>> Login(LoginRequest request, CancellationToken ct)
    {
        // A locked site refuses to even authenticate: the login page renders
        // the expiry message (with the renewal contact) instead of the form.
        if (_licenseService.NeedsBlocking())
            return StatusCode(StatusCodes.Status402PaymentRequired, new { message = _licenseService.GetState().Message });

        try
        {
            // Host = the address the browser opened (branded subdomain =
            // tenant hint for Cloud; ignored by OnPrem's resolver).
            return Ok(await _authService.LoginAsync(request, Request.Host.Host, ct));
        }
        catch (AppException ex)
        {
            return Unauthorized(new { message = ex.Message });
        }
    }

    /// <summary>
    /// Step 1 of self-service recovery: email a 6-digit code to the address
    /// already on the user's profile. Anonymous (there is no session yet) and
    /// rate-limited by the SAME policy as login, so this cannot be used to
    /// hammer an inbox.
    ///
    /// <para><c>[AllowAnonymous]</c> here is documentation rather than a
    /// bypass -- there is no global fallback policy -- but it states the intent
    /// that this route must never grow an auth requirement.</para>
    /// </summary>
    [AllowAnonymous]
    [EnableRateLimiting("auth")]
    [HttpPost("forgot-password")]
    public async Task<ActionResult<RequestPasswordResetResponse>> ForgotPassword(
        RequestPasswordResetRequest request, CancellationToken ct)
    {
        try
        {
            var result = await _passwordReset.RequestCodeAsync(request, Request.Host.Host, ct);

            // Delivery failures are logged here and deliberately NOT returned:
            // the client receives the same sentence as every other outcome, or
            // this anonymous endpoint would reveal which usernames exist.
            if (result.DeliveryError is not null)
                _logger.LogWarning(
                    "Password reset code could not be emailed to {Host}: {Error}",
                    Request.Host.Host, result.DeliveryError);

            // Rebuilt without DeliveryError so it can never be serialized.
            return Ok(new RequestPasswordResetResponse(result.Message));
        }
        catch (AppException ex)
        {
            // Server-wide conditions only (SMTP not configured) -- identical
            // for every caller, so a 400 leaks nothing about the account.
            return BadRequest(new { message = ex.Message });
        }
    }

    /// <summary>Step 2: trade a valid, unexpired, un-guessed-out code for a new
    /// password. Wrong username, wrong code, expired code and over-attempted
    /// code all answer with the same sentence.</summary>
    [AllowAnonymous]
    [EnableRateLimiting("auth")]
    [HttpPost("reset-password")]
    public async Task<IActionResult> ResetPasswordWithCode(
        ResetPasswordWithOtpRequest request, CancellationToken ct)
    {
        try
        {
            await _passwordReset.ResetAsync(request, Request.Host.Host, ct);
            return Ok(new { message = "Password updated. You can sign in now." });
        }
        catch (AppException ex)
        {
            return BadRequest(new { message = ex.Message });
        }
    }
}
