using MasterPOS.Application.Utility;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace MasterPOS.Api.Controllers;

[Authorize]
[ApiController]
[Route("api/utility/audit-log")]
public class AuditLogController : ControllerBase
{
    private readonly IAuditLogQueryService _auditLog;

    public AuditLogController(IAuditLogQueryService auditLog) => _auditLog = auditLog;

    [HttpGet]
    public async Task<ActionResult<IReadOnlyList<AuditLogEntryDto>>> List(
        [FromQuery] DateOnly? fromDate, [FromQuery] DateOnly? toDate, [FromQuery] string? entityType, CancellationToken ct)
        => Ok(await _auditLog.ListAsync(fromDate, toDate, entityType, ct));

    /// <summary>The IRD field-level change trail: every entity mutation
    /// with its old→new property diffs. The /api/utility/audit-log endpoint
    /// carries the prose business events; this carries the raw data diffs.</summary>
    [HttpGet("changes")]
    public async Task<ActionResult<IReadOnlyList<AuditTrailEntryDto>>> ListChanges(
        [FromQuery] DateOnly? fromDate, [FromQuery] DateOnly? toDate, [FromQuery] string? entityType, CancellationToken ct)
        => Ok(await _auditLog.ListStructuredAsync(fromDate, toDate, entityType, ct));
}
