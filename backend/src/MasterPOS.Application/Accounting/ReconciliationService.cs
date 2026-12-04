using MasterPOS.Application.Common;
using MasterPOS.Domain.Accounting;
using MasterPOS.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace MasterPOS.Application.Accounting;

/// <summary>Saves and re-opens bank/party reconciliation statements.</summary>
public class ReconciliationService : IReconciliationService
{
    private static readonly HashSet<string> AllowedKinds = new(StringComparer.OrdinalIgnoreCase) { "Bank", "Party" };

    private readonly MasterPosDbContext _db;
    private readonly ICurrentUserContext _currentUser;

    public ReconciliationService(MasterPosDbContext db, ICurrentUserContext currentUser)
    {
        _db = db;
        _currentUser = currentUser;
    }

    public async Task<IReadOnlyList<ReconciliationSavedDto>> ListAsync(string kind, CancellationToken ct = default)
    {
        var companyId = _currentUser.CompanyId;
        var users = await _db.Users
            .Where(u => u.CompanyId == companyId)
            .Select(u => new { u.Id, u.FullName })
            .ToDictionaryAsync(u => u.Id, u => u.FullName, ct);

        var rows = await _db.ReconciliationRecords
            .Where(r => r.CompanyId == companyId && !r.IsDeleted && r.Kind == kind)
            .OrderByDescending(r => r.CreatedAtUtc)
            .Select(r => new
            {
                r.Id, r.Kind, r.AsOfDate, r.RefId, r.RefName, r.BookBalance,
                r.DepositsInTransit, r.OutstandingIssued, r.ClosingBalance,
                r.Adjustments, r.EnteredBalance, r.IsReconciled, r.CreatedAtUtc, r.CreatedByUserId,
            })
            .ToListAsync(ct);

        return rows
            .Select(r => new ReconciliationSavedDto(r.Id, r.Kind, r.AsOfDate, r.RefId, r.RefName,
                r.BookBalance, r.DepositsInTransit, r.OutstandingIssued, r.ClosingBalance,
                r.Adjustments, r.EnteredBalance, r.IsReconciled, r.CreatedAtUtc,
                r.CreatedByUserId != null && users.TryGetValue(r.CreatedByUserId.Value, out var n) ? n : null))
            .ToList();
    }

    public async Task<ReconciliationSavedDto> GetAsync(Guid id, CancellationToken ct = default)
    {
        var record = await _db.ReconciliationRecords
            .FirstOrDefaultAsync(r => r.Id == id && r.CompanyId == _currentUser.CompanyId && !r.IsDeleted, ct)
            ?? throw new AppException("The saved reconciliation was not found.");

        var users = await _db.Users
            .Where(u => u.CompanyId == _currentUser.CompanyId)
            .Select(u => new { u.Id, u.FullName })
            .ToDictionaryAsync(u => u.Id, u => u.FullName, ct);

        return new ReconciliationSavedDto(record.Id, record.Kind, record.AsOfDate, record.RefId,
            record.RefName, record.BookBalance, record.DepositsInTransit, record.OutstandingIssued,
            record.ClosingBalance, record.Adjustments, record.EnteredBalance, record.IsReconciled,
            record.CreatedAtUtc,
            record.CreatedByUserId != null && users.TryGetValue(record.CreatedByUserId.Value, out var n) ? n : null);
    }

    public async Task<ReconciliationSavedDto> SaveAsync(ReconciliationSaveRequest request, CancellationToken ct = default)
    {
        if (!AllowedKinds.Contains(request.Kind))
            throw new AppException($"Unknown reconciliation kind '{request.Kind}'.");

        var record = new ReconciliationRecord
        {
            CompanyId = _currentUser.CompanyId,
            Kind = request.Kind,
            AsOfDate = request.AsOfDate,
            RefId = request.RefId,
            RefName = request.RefName,
            BookBalance = request.BookBalance,
            DepositsInTransit = request.DepositsInTransit,
            OutstandingIssued = request.OutstandingIssued,
            ClosingBalance = request.ClosingBalance,
            Adjustments = request.Adjustments,
            EnteredBalance = request.EnteredBalance,
            IsReconciled = request.IsReconciled,
            CreatedByUserId = _currentUser.UserId,
        };
        _db.ReconciliationRecords.Add(record);
        await _db.SaveChangesAsync(ct);

        return await GetAsync(record.Id, ct);
    }

    public async Task DeleteAsync(Guid id, CancellationToken ct = default)
    {
        var record = await _db.ReconciliationRecords
            .FirstOrDefaultAsync(r => r.Id == id && r.CompanyId == _currentUser.CompanyId && !r.IsDeleted, ct)
            ?? throw new AppException("The saved reconciliation was not found.");

        record.IsDeleted = true;
        record.ModifiedAtUtc = DateTime.UtcNow;
        record.ModifiedByUserId = _currentUser.UserId;
        await _db.SaveChangesAsync(ct);
    }
}