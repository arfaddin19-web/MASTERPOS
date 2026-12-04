using MasterPOS.Api.Licensing;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace MasterPOS.Api.Controllers;

/// <summary>License status + renewal upload. Anonymous on purpose: an expired
/// or never-activated site must still be able to report its state and accept
/// a renewed file from the SPA's license screen without signing in.</summary>
[AllowAnonymous]
[ApiController]
[Route("api/license")]
public class LicenseController : ControllerBase
{
    private readonly LicenseService _licenseService;

    public LicenseController(LicenseService licenseService) => _licenseService = licenseService;

    [HttpGet]
    public ActionResult<LicenseStateDto> Get() => Ok(_licenseService.GetState());

    /// <summary>Uploads a replacement license.dat (the JSON file the issuing
    /// tool produced) and returns the new state.</summary>
    [HttpPost]
    [RequestSizeLimit(64 * 1024)]
    public async Task<ActionResult<LicenseStateDto>> Upload(IFormFile file)
    {
        if (file == null || file.Length == 0)
            return BadRequest(new { message = "No license file was provided." });

        using var stream = new MemoryStream();
        await file.CopyToAsync(stream);
        return Ok(_licenseService.Apply(stream.ToArray()));
    }
}