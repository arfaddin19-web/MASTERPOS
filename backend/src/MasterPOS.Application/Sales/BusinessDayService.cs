using MasterPOS.Application.Common;
using MasterPOS.Domain.Sales;
using MasterPOS.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace MasterPOS.Application.Sales;

public interface IBusinessDayService
{
    Task<BusinessDaySummaryDto> GetSummaryAsync(DateOnly businessDate, CancellationToken ct = default);
    Task<BusinessDaySummaryDto> EndAsync(EndDayRequest request, CancellationToken ct = default);
    Task<BusinessDaySummaryDto> ReopenAsync(DateOnly businessDate, CancellationToken ct = default);
    Task EnsureDateOpenAsync(Guid companyId, Guid branchId, DateOnly businessDate, string activity, CancellationToken ct = default);
}

/// <summary>The branch-wide close of a business day ("Day End"). It tallies the
/// ledger for the whole day (sales by mode, refunds, payouts) but the drawer
/// reconciliation itself is the sum of every terminal's closed session — so a
/// day can only end once every terminal that moved cash that day has a closed
/// session. Ending the day freezes it: new sales/returns/payouts for that
/// business date are rejected until the day is reopened.</summary>
public class BusinessDayService : IBusinessDayService
{
    private readonly MasterPosDbContext _db;
    private readonly ICurrentUserContext _currentUser;
    private readonly IAuditLogger _auditLogger;

    public BusinessDayService(MasterPosDbContext db, ICurrentUserContext currentUser, IAuditLogger auditLogger)
    {
        _db = db;
        _currentUser = currentUser;
        _auditLogger = auditLogger;
    }

    public async Task<BusinessDaySummaryDto> GetSummaryAsync(DateOnly businessDate, CancellationToken ct = default)
    {
        var companyId = _currentUser.CompanyId;
        var branchId = await ResolveBranchAsync(companyId, ct);
        var (fromUtc, toUtc) = DayWindow(businessDate);

        var tally = await SessionCashTally.ComputeAsync(_db, companyId, branchId, fromUtc, toUtc, null, ct);
        var sessions = await ClosedSessionsInDayAsync(companyId, branchId, fromUtc, toUtc, ct);
        var record = await _db.BusinessDays
            .SingleOrDefaultAsync(b => b.CompanyId == companyId && b.BranchId == branchId
                && b.BusinessDate == businessDate && !b.IsDeleted, ct);

        var unclosed = await UnclosedTerminalsAsync(companyId, branchId, fromUtc, toUtc, ct, sessions);
        var openTables = await OccupiedTablesAsync(companyId, branchId, ct);

        if (record is not null)
        {
            return new BusinessDaySummaryDto(record.BusinessDate, record.Notes, record.ClosedAtUtc,
                record.CashCollected, record.CardCollected, record.OtherCollected,
                record.RefundCash, record.PayoutTotal, record.ExpectedCashTotal,
                sessions, unclosed, openTables);
        }

var expected = sessions.Sum(s => s.ExpectedCash);
        var declared = sessions.Sum(s => s.DeclaredCash);
        var variance = sessions.Sum(s => s.Variance);
        return new BusinessDaySummaryDto(businessDate, null, null,
            tally.CashCollected, tally.CardCollected, tally.OtherCollected,
            tally.RefundCash, tally.PayoutTotal, expected,
            sessions, unclosed, openTables);
    }

    public async Task<BusinessDaySummaryDto> EndAsync(EndDayRequest request, CancellationToken ct = default)
    {
        if (request.DeclaredCashTotal < 0)
            throw new AppException("The declared cash total cannot be negative.");
        var declared = Math.Round(request.DeclaredCashTotal, 2);

        var companyId = _currentUser.CompanyId;
        var branchId = await ResolveBranchAsync(companyId, ct);
        var (fromUtc, toUtc) = DayWindow(request.BusinessDate);

        var summary = await GetSummaryAsync(request.BusinessDate, ct);
        var openTables = summary.OpenTables;
        if (openTables.Count > 0)
            throw new AppException(
                $"Day cannot end yet: these tables are still occupied — {string.Join(", ", openTables.Select(t => $"'{t}'"))}. Clear those tables first (close or cancel their bills).");

        var block = summary.UnclosedTerminals;
        if (block.Count > 0)
            throw new AppException(
                $"Day cannot end yet: no closed session covers {string.Join(", ", block.Select(t => $"'{t}'"))}. Close those terminal sessions first.");

        var openSessions = await _db.PosSessions
            .Where(s => s.CompanyId == companyId && s.BranchId == branchId && s.ClosedAtUtc == null)
            .Select(s => s.TerminalName)
            .ToListAsync(ct);
        if (openSessions.Count > 0)
            throw new AppException(
                $"Day cannot end yet: sessions are still open on {string.Join(", ", openSessions.Select(t => $"'{t}'"))}.");

        var existing = await _db.BusinessDays
            .SingleOrDefaultAsync(b => b.CompanyId == companyId && b.BranchId == branchId
                && b.BusinessDate == request.BusinessDate && !b.IsDeleted, ct);
        if (existing is not null)
            throw new AppException($"The business day {request.BusinessDate} is already closed — reopen it if you need to keep billing.");

        var sessions = await ClosedSessionsInDayAsync(companyId, branchId, fromUtc, toUtc, ct);

        var day = new BusinessDay
        {
            CompanyId = companyId,
            BranchId = branchId,
            BusinessDate = request.BusinessDate,
            ClosedAtUtc = DateTime.UtcNow,
            ClosedByUserId = _currentUser.UserId,
            CashCollected = sessions.Sum(s => s.CashCollected),
            CardCollected = sessions.Sum(s => s.CardCollected),
            OtherCollected = sessions.Sum(s => s.OtherCollected),
            RefundCash = sessions.Sum(s => s.RefundCash),
            PayoutTotal = sessions.Sum(s => s.PayoutTotal),
            ExpectedCashTotal = sessions.Sum(s => s.ExpectedCash),
            DeclaredCashTotal = declared,
            VarianceTotal = Math.Round(declared - sessions.Sum(s => s.ExpectedCash), 2),
            Notes = string.IsNullOrWhiteSpace(request.Notes) ? null : request.Notes.Trim(),
        };
        _db.BusinessDays.Add(day);
        await _db.SaveChangesAsync(ct);

        await _auditLogger.LogAsync("Closed", "Sales.BusinessDays", day.Id,
            $"business day {request.BusinessDate} ended — expected Rs. {day.ExpectedCashTotal:0.00}, declared Rs. {declared:0.00}, variance Rs. {day.VarianceTotal:0.00}", ct);

        return await GetSummaryAsync(request.BusinessDate, ct);
    }

    public async Task<BusinessDaySummaryDto> ReopenAsync(DateOnly businessDate, CancellationToken ct = default)
    {
        var companyId = _currentUser.CompanyId;
        var branchId = await ResolveBranchAsync(companyId, ct);
        var record = await _db.BusinessDays
            .SingleOrDefaultAsync(b => b.CompanyId == companyId && b.BranchId == branchId
                && b.BusinessDate == businessDate && !b.IsDeleted, ct)
            ?? throw new AppException($"The business day {businessDate} is not closed.");

        record.IsDeleted = true;
        await _db.SaveChangesAsync(ct);

        await _auditLogger.LogAsync("Reopened", "Sales.BusinessDays", record.Id,
            $"reopened the business day {businessDate}", ct);
        return await GetSummaryAsync(businessDate, ct);
    }

    public async Task EnsureDateOpenAsync(Guid companyId, Guid branchId, DateOnly businessDate, string activity, CancellationToken ct = default)
    {
        var closed = await _db.BusinessDays
            .AnyAsync(b => b.CompanyId == companyId && b.BranchId == branchId
                && b.BusinessDate == businessDate && !b.IsDeleted, ct);
        if (closed)
            throw new AppException(
                $"The business day {businessDate} has ended at this branch — {activity} are not allowed until the day is reopened.");
    }

    // ---------- Internals ----------

    private static (DateTime FromUtc, DateTime ToUtc) DayWindow(DateOnly businessDate)
    {
        var from = new DateTime(businessDate.Year, businessDate.Month, businessDate.Day, 0, 0, 0, DateTimeKind.Utc);
        return (from, from.AddDays(1));
    }

    private async Task<List<ClosedSessionDto>> ClosedSessionsInDayAsync(
        Guid companyId, Guid branchId, DateTime fromUtc, DateTime toUtc, CancellationToken ct)
    {
        var sessions = await _db.PosSessions
            .Where(s => s.CompanyId == companyId && s.BranchId == branchId
                && s.ClosedAtUtc >= fromUtc && s.ClosedAtUtc < toUtc)
            .OrderBy(s => s.ClosedAtUtc)
            .ToListAsync(ct);

        var userIds = sessions.Select(s => s.OpenedByUserId ?? s.CashierUserId ?? Guid.Empty)
            .Where(u => u != Guid.Empty).Distinct().ToList();
        var users = userIds.Count > 0
            ? await _db.Users.Where(u => userIds.Contains(u.Id)).ToDictionaryAsync(u => u.Id, u => u.FullName, ct)
            : new Dictionary<Guid, string>();

        return sessions.Select(s => new ClosedSessionDto(s.Id, s.TerminalName,
            (s.OpenedByUserId ?? s.CashierUserId) is { } uid ? users.GetValueOrDefault(uid) : null,
            s.FloatAmount, s.OpenedAtUtc, s.ClosedAtUtc!.Value,
            s.CashCollected, s.CardCollected, s.OtherCollected,
            s.RefundCash, s.PayoutTotal, s.ExpectedCash,
            s.DeclaredCash ?? 0m, s.Variance)).ToList();
    }

    /// <summary>The terminals that touched cash (closed a paid bill, gave a
    /// refund or drew a payout) on the given day but have no closed session
    /// covering that day — these block Day End until reconciled.</summary>
    private async Task<List<string>> UnclosedTerminalsAsync(
        Guid companyId, Guid branchId, DateTime fromUtc, DateTime toUtc, CancellationToken ct,
        List<ClosedSessionDto> closedSessions)
    {
        var covered = closedSessions.Select(s => s.TerminalName).ToHashSet();

        var orderTerminals = await _db.Orders
            .Where(o => o.CompanyId == companyId && o.BranchId == branchId
                && o.Status == Domain.Common.OrderStatus.Paid
                && o.ClosedAtUtc >= fromUtc && o.ClosedAtUtc < toUtc)
            .Select(o => o.TerminalName ?? "Default")
            .Distinct()
            .ToListAsync(ct);
        var payoutTerminals = await _db.CashPayouts
            .Where(p => p.CompanyId == companyId && p.BranchId == branchId
                && p.PayoutDateUtc >= fromUtc && p.PayoutDateUtc < toUtc)
            .Select(p => p.TerminalName ?? "Default")
            .Distinct()
            .ToListAsync(ct);
        var returnTerminals = await _db.SalesReturns
            .Where(r => r.CompanyId == companyId && r.BranchId == branchId
                && r.ReturnedAtUtc >= fromUtc && r.ReturnedAtUtc < toUtc)
            .Select(r => r.TerminalName ?? "Default")
            .Distinct()
            .ToListAsync(ct);

        return orderTerminals.Concat(payoutTerminals).Concat(returnTerminals)
            .Distinct()
            .Where(t => !covered.Contains(t))
            .OrderBy(t => t)
            .ToList();
    }

    /// <summary>The tables with a live, unpaid bill still sitting on them
    /// (open, part-paid or held orders). These must be cleared — the bill
    /// closed or cancelled — before the day can end.</summary>
    private async Task<List<string>> OccupiedTablesAsync(Guid companyId, Guid branchId, CancellationToken ct)
    {
        var open = await _db.Orders
            .Where(o => o.CompanyId == companyId && o.BranchId == branchId
                && o.TableId != null
                && (o.Status == Domain.Common.OrderStatus.Open
                    || o.Status == Domain.Common.OrderStatus.PartiallyPaid
                    || o.Status == Domain.Common.OrderStatus.OnHold))
            .Select(o => new { o.TableId, o.OrderNumber })
            .ToListAsync(ct);

        var tableIds = open.Select(o => o.TableId!.Value).Distinct().ToList();
        var tableNames = new Dictionary<Guid, string>();
        if (tableIds.Count > 0)
        {
            foreach (var t in await _db.DiningTables
                .Where(t => tableIds.Contains(t.Id))
                .Select(t => new { t.Id, t.TableNumber })
                .ToListAsync(ct))
                tableNames[t.Id] = t.TableNumber;
        }

        return open
            .Select(o => tableNames.GetValueOrDefault(o.TableId!.Value) ?? o.OrderNumber)
            .Distinct()
            .OrderBy(n => n)
            .ToList();
    }

    private async Task<Guid> ResolveBranchAsync(Guid companyId, CancellationToken ct)
        => _currentUser.BranchId
            ?? await _db.Branches
                .Where(b => b.CompanyId == companyId)
                .OrderBy(b => b.Name)
                .Select(b => (Guid?)b.Id)
                .FirstOrDefaultAsync(ct)
            ?? throw new AppException("No branch is assigned to close the business day.");
}