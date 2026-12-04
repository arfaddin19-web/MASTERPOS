using System.Text.Json;
using MasterPOS.Application.Common;
using MasterPOS.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace MasterPOS.Application.Utility;

public class AuditLogQueryService : IAuditLogQueryService
{
    private readonly MasterPosDbContext _db;
    private readonly ICurrentUserContext _currentUser;

    public AuditLogQueryService(MasterPosDbContext db, ICurrentUserContext currentUser)
    {
        _db = db;
        _currentUser = currentUser;
    }

    public async Task<IReadOnlyList<AuditLogEntryDto>> ListAsync(
        DateOnly? fromDate = null, DateOnly? toDate = null, string? entityType = null, CancellationToken ct = default)
    {
        var query = _db.AuditLogEntries.Where(a => a.CompanyId == _currentUser.CompanyId);
        if (fromDate is { } from)
            query = query.Where(a => a.OccurredAtUtc >= from.ToDateTime(TimeOnly.MinValue, DateTimeKind.Utc));
        if (toDate is { } to)
            query = query.Where(a => a.OccurredAtUtc < to.AddDays(1).ToDateTime(TimeOnly.MinValue, DateTimeKind.Utc));
        if (!string.IsNullOrWhiteSpace(entityType))
            query = query.Where(a => a.EntityType == entityType);

        var entries = await query.OrderByDescending(a => a.OccurredAtUtc).Take(500).ToListAsync(ct);
        return entries.Select(a => new AuditLogEntryDto(
            a.Id, a.UserId, a.Action, a.EntityType, a.EntityId, a.Description, a.OccurredAtUtc)).ToList();
    }

    public async Task<IReadOnlyList<AuditTrailEntryDto>> ListStructuredAsync(
        DateOnly? fromDate = null, DateOnly? toDate = null, string? entityType = null, CancellationToken ct = default)
    {
        var query = _db.AuditTrailEntries.Where(a => a.CompanyId == _currentUser.CompanyId);
        if (fromDate is { } from)
            query = query.Where(a => a.OccurredAtUtc >= from.ToDateTime(TimeOnly.MinValue, DateTimeKind.Utc));
        if (toDate is { } to)
            query = query.Where(a => a.OccurredAtUtc < to.AddDays(1).ToDateTime(TimeOnly.MinValue, DateTimeKind.Utc));
        if (!string.IsNullOrWhiteSpace(entityType))
            query = query.Where(a => a.EntityName == entityType);

        var rows = await (from t in query
                          join u in _db.Users on t.UserId equals u.Id into uj
                          from u in uj.DefaultIfEmpty()
                          orderby t.OccurredAtUtc descending
                          select new { Trail = t, UserName = u != null ? u.Username : null })
                          .Take(500)
                          .ToListAsync(ct);

        return rows.Select(r => new AuditTrailEntryDto(
            r.Trail.Id, r.Trail.UserId, r.UserName, r.Trail.Action, r.Trail.EntityName, r.Trail.EntityId,
            r.Trail.Summary, ParseChanges(r.Trail.PropertyChangesJson), r.Trail.OccurredAtUtc)).ToList();
    }

    private static IReadOnlyList<AuditTrailChangeDto> ParseChanges(string json)
    {
        try
        {
            return JsonSerializer.Deserialize<List<AuditTrailChangeDto>>(json)
                ?? new List<AuditTrailChangeDto>();
        }
        catch
        {
            return new List<AuditTrailChangeDto>();
        }
    }
}
