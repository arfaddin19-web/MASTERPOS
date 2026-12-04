using MasterPOS.Api.Licensing;
using MasterPOS.Application.Auth;
using MasterPOS.Application.Common;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;

namespace MasterPOS.Api.Controllers;

[ApiController]
[Route("api/auth")]
public class AuthController : ControllerBase
{
    private readonly IAuthService _authService;
    private readonly LicenseService _licenseService;

    public AuthController(IAuthService authService, LicenseService licenseService)
    {
        _authService = authService;
        _licenseService = licenseService;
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
}
