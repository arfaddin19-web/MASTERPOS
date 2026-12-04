using MasterPOS.Application.Common;
using MasterPOS.Application.Masters;
using MasterPOS.Domain.Sales;
using MasterPOS.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace MasterPOS.Application.Sales;

public interface IPosSessionService
{
    Task<PosSessionSummaryDto> OpenAsync(OpenSessionRequest request, CancellationToken ct = default);
    Task<IReadOnlyList<OpenSessionListDto>> ListOpenAsync(CancellationToken ct = default);
    Task<PosSessionSummaryDto?> GetSummaryAsync(string terminalName, CancellationToken ct = default);
    Task<ClosedSessionDto> CloseAsync(Guid id, CloseSessionRequest request, CancellationToken ct = default);
    Task<ClosedSessionDto> ReopenAsync(Guid id, CancellationToken ct = default);
    Task RequireOpenBeforeBillAsync(string? terminalName, CancellationToken ct = default);
}

/// <summary>Per-terminal cashier sessions on the billing floor. A session opens
/// with a counted float, runs against the ledger in real time (expected cash =
/// float + net cash collected − cash refunds − payouts for that terminal over
/// the window), and closes against the cashier's physical count — the variance
/// is the drawer audit. Day End is built purely on top of these closings.</summary>
public class PosSessionService : IPosSessionService
{
    private readonly MasterPosDbContext _db;
    private readonly ICurrentUserContext _currentUser;
    private readonly IAuditLogger _auditLogger;
    private readonly IDeviceBindingService _devices;

    public PosSessionService(MasterPosDbContext db, ICurrentUserContext currentUser, IAuditLogger auditLogger,
        IDeviceBindingService devices)
    {
        _db = db;
        _currentUser = currentUser;
        _auditLogger = auditLogger;
        _devices = devices;
    }

    public async Task<PosSessionSummaryDto> OpenAsync(OpenSessionRequest request, CancellationToken ct = default)
    {
        var terminal = NormalizeTerminal(request.TerminalName);
        // Device lock: a browser registered to Counter 2 can't open a session
        // as Counter 1 — the whole point of the registration gate. No header
        // (scripts/tests) or no binding (not yet registered) no-ops.
        await _devices.EnforceAsync(terminal, ct);
        if (request.Float < 0)
            throw new AppException("The opening float cannot be negative.");
        var floatAmount = Math.Round(request.Float, 2);

        var companyId = _currentUser.CompanyId;
        var branchId = await ResolveBranchAsync(companyId, ct);
        var known = await _db.Terminals
            .AnyAsync(t => t.CompanyId == companyId && t.BranchId == branchId
                && t.Name == terminal && t.IsActive && !t.IsDeleted, ct);
        if (!known)
            throw new AppException(
                $"'{terminal}' is not an active terminal at this branch. Pick your terminal from the POS header (add it under Settings → Terminals if it's new).");

        var existing = await _db.PosSessions
            .SingleOrDefaultAsync(s => s.CompanyId == companyId && s.BranchId == branchId
                && s.TerminalName == terminal && s.ClosedAtUtc == null, ct);
        if (existing is not null)
        {
            var openerName = (existing.OpenedByUserId ?? existing.CashierUserId) is { } uid
                ? await _db.Users.Where(u => u.Id == uid).Select(u => u.FullName).FirstOrDefaultAsync(ct)
                : "—";
            throw new AppException(
                $"A session is already open on '{terminal}' (opened {existing.OpenedAtUtc:HH:mm} UTC by {openerName}).");
        }

        // One open session per cashier, across the whole branch — a register
        // can be used by one cashier at a time, so a session on another
        // terminal of this branch blocks the opener until they end it first.
        var elsewhere = await _db.PosSessions
            .Where(s => s.CompanyId == companyId && s.BranchId == branchId
                && (s.OpenedByUserId == _currentUser.UserId || s.CashierUserId == _currentUser.UserId)
                && s.TerminalName != terminal && s.ClosedAtUtc == null)
            .Select(s => s.TerminalName)
            .FirstOrDefaultAsync(ct);
        if (elsewhere is not null)
            throw new AppException(
                $"You already have a session open on '{elsewhere}'. Only one session per cashier is allowed — end that session first (Session End on '{elsewhere}') before opening one on '{terminal}'.");

        var session = new PosSession
        {
            CompanyId = companyId,
            BranchId = branchId,
            TerminalName = terminal,
            CashierUserId = _currentUser.UserId,
            OpenedByUserId = _currentUser.UserId,
            FloatAmount = floatAmount,
            OpenedAtUtc = DateTime.UtcNow,
        };
        _db.PosSessions.Add(session);
        await _db.SaveChangesAsync(ct);

        await _auditLogger.LogAsync("Opened", "Sales.PosSessions", session.Id,
            $"session opened on '{terminal}' with float Rs. {floatAmount:0.00}", ct);
        return await GetSummaryAsync(terminal, ct) ?? throw new AppException("Session did not open.");
    }

    public async Task<IReadOnlyList<OpenSessionListDto>> ListOpenAsync(CancellationToken ct = default)
    {
        var branchId = _currentUser.BranchId ?? (await _db.Branches
            .Where(b => b.CompanyId == _currentUser.CompanyId).OrderBy(b => b.Name)
            .Select(b => (Guid?)b.Id).FirstOrDefaultAsync(ct));
        if (branchId is null) return Array.Empty<OpenSessionListDto>();

        var rows = await _db.PosSessions
            .Where(s => s.CompanyId == _currentUser.CompanyId && s.BranchId == branchId && s.ClosedAtUtc == null)
            .OrderBy(s => s.OpenedAtUtc)
            .ToListAsync(ct);

        var userIds = rows.SelectMany(r => new[] { r.CashierUserId, r.OpenedByUserId })
            .Where(u => u != null).Cast<Guid>().Distinct().ToList();
        var users = userIds.Count > 0
            ? await _db.Users.Where(u => userIds.Contains(u.Id)).ToDictionaryAsync(u => u.Id, u => u.FullName, ct)
            : new Dictionary<Guid, string>();

        return rows.Select(s => new OpenSessionListDto(s.Id, s.TerminalName,
            (s.OpenedByUserId ?? s.CashierUserId) is { } uid ? users.GetValueOrDefault(uid) : null,
            s.FloatAmount, s.OpenedAtUtc)).ToList();
    }

    public async Task<PosSessionSummaryDto?> GetSummaryAsync(string terminalName, CancellationToken ct = default)
    {
        var terminal = NormalizeTerminal(terminalName);
        var branchId = _currentUser.BranchId ?? (await _db.Branches
            .Where(b => b.CompanyId == _currentUser.CompanyId).OrderBy(b => b.Name)
            .Select(b => (Guid?)b.Id).FirstOrDefaultAsync(ct));
        if (branchId is null) return null;

        var session = await _db.PosSessions
            .SingleOrDefaultAsync(s => s.CompanyId == _currentUser.CompanyId && s.BranchId == branchId
                && s.TerminalName == terminal && s.ClosedAtUtc == null, ct);
        if (session is null) return null;

        var tally = await SessionCashTally.ComputeAsync(_db, session.CompanyId, session.BranchId,
            session.OpenedAtUtc, DateTime.UtcNow, session.TerminalName, ct);
        var cashierName = (session.OpenedByUserId ?? session.CashierUserId) is { } uid
            ? await _db.Users.Where(u => u.Id == uid).Select(u => u.FullName).FirstOrDefaultAsync(ct)
            : null;

        return new PosSessionSummaryDto(session.Id, session.TerminalName, cashierName, session.FloatAmount,
            session.OpenedAtUtc, tally.CashCollected, tally.CardCollected, tally.OtherCollected,
            tally.RefundCash, tally.PayoutTotal, tally.ExpectedCash(session.FloatAmount),
            session.OpenedByUserId ?? session.CashierUserId);
    }

    public async Task<ClosedSessionDto> CloseAsync(Guid id, CloseSessionRequest request, CancellationToken ct = default)
    {
        if (request.DeclaredCash < 0)
            throw new AppException("The declared cash cannot be negative.");

        var session = await _db.PosSessions
            .SingleOrDefaultAsync(s => s.Id == id && s.CompanyId == _currentUser.CompanyId && !s.IsDeleted, ct)
            ?? throw new AppException("Session not found.");
        if (session.ClosedAtUtc is not null)
            throw new AppException($"The session on '{session.TerminalName}' is already closed.");

        await EnsureOpenerAsync(session, "close", ct);

        var now = DateTime.UtcNow;
        var tally = await SessionCashTally.ComputeAsync(_db, session.CompanyId, session.BranchId,
            session.OpenedAtUtc, now, session.TerminalName, ct);
        var expected = tally.ExpectedCash(session.FloatAmount);
        var declared = Math.Round(request.DeclaredCash, 2);

        session.CashCollected = tally.CashCollected;
        session.CardCollected = tally.CardCollected;
        session.OtherCollected = tally.OtherCollected;
        session.RefundCash = tally.RefundCash;
        session.PayoutTotal = tally.PayoutTotal;
        session.ExpectedCash = expected;
        session.DeclaredCash = declared;
        session.Variance = Math.Round(declared - expected, 2);
        session.ClosingNote = string.IsNullOrWhiteSpace(request.Note) ? null : request.Note.Trim();
        session.ClosedAtUtc = now;
        session.ClosedByUserId = _currentUser.UserId;
        await _db.SaveChangesAsync(ct);

        await _auditLogger.LogAsync("Closed", "Sales.PosSessions", session.Id,
            $"session on '{session.TerminalName}' closed — expected Rs. {expected:0.00}, declared Rs. {declared:0.00}, variance Rs. {session.Variance:0.00}", ct);

        return await ToClosedDtoAsync(session, ct);
    }

    public async Task<ClosedSessionDto> ReopenAsync(Guid id, CancellationToken ct = default)
    {
        var session = await _db.PosSessions
            .SingleOrDefaultAsync(s => s.Id == id && s.CompanyId == _currentUser.CompanyId && !s.IsDeleted, ct)
            ?? throw new AppException("Session not found.");
        if (session.ClosedAtUtc is null)
            throw new AppException($"The session on '{session.TerminalName}' is already open.");

        await EnsureOpenerAsync(session, "reopen", ct);

        session.ClosedAtUtc = null;
        session.ClosedByUserId = null;
        session.DeclaredCash = null;
        await _db.SaveChangesAsync(ct);

        await _auditLogger.LogAsync("Reopened", "Sales.PosSessions", session.Id,
            $"reopened the closed session on '{session.TerminalName}'", ct);

        session.ClosedAtUtc = DateTime.UtcNow;
        return await ToClosedDtoAsync(session, ct);
    }

    private async Task<ClosedSessionDto> ToClosedDtoAsync(PosSession s, CancellationToken ct)
    {
        var cashierName = (s.OpenedByUserId ?? s.CashierUserId) is { } uid
            ? await _db.Users.Where(u => u.Id == uid).Select(u => u.FullName).FirstOrDefaultAsync(ct)
            : null;
        return new ClosedSessionDto(s.Id, s.TerminalName, cashierName, s.FloatAmount,
            s.OpenedAtUtc, s.ClosedAtUtc ?? DateTime.UtcNow,
            s.CashCollected, s.CardCollected, s.OtherCollected,
            s.RefundCash, s.PayoutTotal, s.ExpectedCash,
            s.DeclaredCash ?? 0m, s.Variance);
    }

    private static string NormalizeTerminal(string? terminal)
        => string.IsNullOrWhiteSpace(terminal) ? "Default" : terminal.Trim();

    /// <summary>Enforces the session-open rule before every cash action: billing
    /// is locked on a POS terminal until a session is open there, and the
    /// session may only be worked by the cashier who opened it. Only ACTIVE
    /// terminals are gated — a terminal-less/legacy bill or an unknown
    /// terminal falls back to the old behaviour instead of locking billing
    /// behind a session it can never open.</summary>
    public async Task RequireOpenBeforeBillAsync(string? terminalName, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(terminalName))
            return;
        var terminal = NormalizeTerminal(terminalName);
        // Device lock at the money path: even if the UI was bypassed, a bill
        // stamped with another register's name is rejected here.
        await _devices.EnforceAsync(terminal, ct);
        var companyId = _currentUser.CompanyId;
        var branchId = await ResolveBranchAsync(companyId, ct);

        var known = await _db.Terminals
            .AnyAsync(t => t.CompanyId == companyId && t.BranchId == branchId
                && t.Name == terminal && t.IsActive && !t.IsDeleted, ct);
        if (!known) return;

        var session = await _db.PosSessions
            .SingleOrDefaultAsync(s => s.CompanyId == companyId && s.BranchId == branchId
                && s.TerminalName == terminal && s.ClosedAtUtc == null, ct);
        if (session is null)
            throw new AppException(
                $"No session is open on '{terminal}' yet — billing is locked until it is. Open one (Session End → Open session) with the counted float.");

        await EnsureOpenerAsync(session, "bill", ct);
    }

    /// <summary>A session opened by one cashier can only be closed/reopened (and
    /// all its billing) by that same cashier — a shared terminal belongs to the
    /// one who logged in and opened it, so the drawer audit can't be crossed
    /// between shifts.</summary>
    private async Task EnsureOpenerAsync(PosSession session, string action, CancellationToken ct)
    {
        if ((session.OpenedByUserId ?? session.CashierUserId) is not { } openerId || openerId == _currentUser.UserId)
            return;

        var openerName = await _db.Users.Where(u => u.Id == openerId).Select(u => u.FullName).FirstOrDefaultAsync(ct);
        throw new AppException(
            $"The session on '{session.TerminalName}' is open under {(string.IsNullOrWhiteSpace(openerName) ? "another cashier" : openerName)}. " +
            $"You may not {action} it — only that cashier can. Have them end the session when their shift is over.");
    }

    private async Task<Guid> ResolveBranchAsync(Guid companyId, CancellationToken ct)
        => _currentUser.BranchId
            ?? await _db.Branches
                .Where(b => b.CompanyId == companyId)
                .OrderBy(b => b.Name)
                .Select(b => (Guid?)b.Id)
                .FirstOrDefaultAsync(ct)
            ?? throw new AppException("No branch is assigned to run a session.");
}