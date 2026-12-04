using MasterPOS.Application.Common;
using MasterPOS.Application.Utility;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace MasterPOS.Api.Controllers;

[Authorize]
[ApiController]
[Route("api/utility/backups")]
public class BackupsController : ControllerBase
{
    private readonly IBackupService _backups;

    public BackupsController(IBackupService backups) => _backups = backups;

    [HttpGet]
    public async Task<ActionResult<IReadOnlyList<BackupLogEntryDto>>> List(CancellationToken ct)
        => Ok(await _backups.ListAsync(ct));

    /// <summary>Settings → Backup's "Run Backup Now" button.</summary>
    [HttpPost]
    public async Task<ActionResult<BackupLogEntryDto>> Trigger(CancellationToken ct)
    {
        try { return Ok(await _backups.TriggerAsync(ct)); }
        catch (AppException ex) { return BadRequest(new { message = ex.Message }); }
    }

    /// <summary>Settings → Backup's "Download" button — streams the .bak file
    /// to the client so it can be saved anywhere (until auto-backup exists,
    /// this is the copy the client keeps).</summary>
    [HttpGet("{id:guid}/download")]
    public async Task<ActionResult> Download(Guid id, CancellationToken ct)
    {
        try
        {
            var path = await _backups.GetFilePathAsync(id, ct);
            return PhysicalFile(path, "application/octet-stream", Path.GetFileName(path));
        }
        catch (AppException ex) { return BadRequest(new { message = ex.Message }); }
    }
}
