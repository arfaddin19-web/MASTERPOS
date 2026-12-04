using MasterPOS.Application.Common;
using MasterPOS.Domain.Masters;
using MasterPOS.Domain.Sales;
using MasterPOS.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace MasterPOS.Application.Masters;

public class TerminalService : ITerminalService
{
    private readonly MasterPosDbContext _db;
    private readonly ICurrentUserContext _currentUser;

    public TerminalService(MasterPosDbContext db, ICurrentUserContext currentUser)
    {
        _db = db;
        _currentUser = currentUser;
    }

    public async Task<TerminalDto> CreateAsync(CreateTerminalRequest request, CancellationToken ct = default)
    {
        var name = ValidateName(request.Name);
        if (!await _db.Branches.AnyAsync(b => b.Id == request.BranchId && b.CompanyId == _currentUser.CompanyId && !b.IsDeleted, ct))
            throw new AppException("The selected branch does not exist.");
        if (await _db.Terminals.AnyAsync(t => t.BranchId == request.BranchId && t.Name == name && !t.IsDeleted, ct))
            throw new AppException($"A terminal named '{name}' already exists at this branch.");

        var terminal = new Terminal
        {
            CompanyId = _currentUser.CompanyId,
            BranchId = request.BranchId,
            Name = name,
            IsActive = true,
        };
        _db.Terminals.Add(terminal);
        await _db.SaveChangesAsync(ct);
        return ToDto(await GetOwnedAsync(terminal.Id, ct));
    }

    public async Task<TerminalDto> UpdateAsync(Guid id, UpdateTerminalRequest request, CancellationToken ct = default)
    {
        var name = ValidateName(request.Name);
        var terminal = await GetOwnedAsync(id, ct);
        if (terminal.Name == name) return ToDto(terminal);

        var duplicate = await _db.Terminals.AnyAsync(
            t => t.Id != id && t.BranchId == terminal.BranchId && t.Name == name && !t.IsDeleted, ct);
        if (duplicate)
            throw new AppException($"A terminal named '{name}' already exists at this branch.");

        var oldName = terminal.Name;
        terminal.Name = name;
        // Device locks point at the terminal BY NAME (same contract as
        // sessions/bills). History keeps its old stamp on purpose, but a
        // binding is live state — leaving it behind would lock the counter PC
        // onto a name that no longer exists and brick its billing. Tracked
        // update so terminal + bindings commit (and audit) atomically.
        var bindings = await _db.DeviceBindings
            .Where(b => b.CompanyId == terminal.CompanyId && b.BranchId == terminal.BranchId
                && b.TerminalName == oldName && !b.IsDeleted)
            .ToListAsync(ct);
        foreach (var binding in bindings)
            binding.TerminalName = name;
        await _db.SaveChangesAsync(ct);
        return ToDto(terminal);
    }

    public async Task<TerminalDto> SetActiveAsync(Guid id, SetTerminalActiveRequest request, CancellationToken ct = default)
    {
        var terminal = await GetOwnedAsync(id, ct);
        if (!request.IsActive && await _db.PosSessions.AnyAsync(s => s.TerminalName == terminal.Name
                && s.CompanyId == _currentUser.CompanyId && s.BranchId == terminal.BranchId && s.ClosedAtUtc == null, ct))
            throw new AppException($"'{terminal.Name}' still has an open session — end it before deactivating the terminal.");

        terminal.IsActive = request.IsActive;
        await _db.SaveChangesAsync(ct);
        return ToDto(terminal);
    }

    public async Task DeleteAsync(Guid id, CancellationToken ct = default)
    {
        var terminal = await GetOwnedAsync(id, ct);
        if (await _db.PosSessions.AnyAsync(s => s.TerminalName == terminal.Name
                && s.CompanyId == _currentUser.CompanyId && s.BranchId == terminal.BranchId, ct)
            || await _db.Orders.AnyAsync(o => o.TerminalName == terminal.Name
                && o.CompanyId == _currentUser.CompanyId && o.BranchId == terminal.BranchId, ct)
            || await _db.CashPayouts.AnyAsync(p => p.TerminalName == terminal.Name
                && p.CompanyId == _currentUser.CompanyId && p.BranchId == terminal.BranchId, ct)
            || await _db.SalesReturns.AnyAsync(r => r.TerminalName == terminal.Name
                && r.CompanyId == _currentUser.CompanyId && r.BranchId == terminal.BranchId, ct))
            throw new AppException($"'{terminal.Name}' has history on the floor — deactivate it instead of deleting.");

        terminal.IsDeleted = true;
        // Live device locks go with it: a bound counter PC must fall back to
        // the registration gate (its terminal no longer exists) instead of
        // holding a lock onto a ghost name. Same transaction as the delete.
        var bindings = await _db.DeviceBindings
            .Where(b => b.CompanyId == terminal.CompanyId && b.BranchId == terminal.BranchId
                && b.TerminalName == terminal.Name && !b.IsDeleted)
            .ToListAsync(ct);
        foreach (var binding in bindings)
            binding.IsDeleted = true;
        await _db.SaveChangesAsync(ct);
    }

    public async Task<TerminalDto> GetAsync(Guid id, CancellationToken ct = default)
        => ToDto(await GetOwnedAsync(id, ct));

    public async Task<IReadOnlyList<TerminalDto>> ListAsync(Guid? branchId = null, bool activeOnly = false, CancellationToken ct = default)
    {
        var query = _db.Terminals
            .Include(t => t.Branch)
            .Where(t => t.CompanyId == _currentUser.CompanyId && !t.IsDeleted);
        if (branchId is { } b)
            query = query.Where(t => t.BranchId == b);
        else if (_currentUser.BranchId is { } ub)
            query = query.Where(t => t.BranchId == ub);
        else
        {
            var firstBranch = await _db.Branches
                .Where(x => x.CompanyId == _currentUser.CompanyId && !x.IsDeleted)
                .OrderBy(x => x.Name).Select(x => (Guid?)x.Id).FirstOrDefaultAsync(ct);
            if (firstBranch is { } fb) query = query.Where(t => t.BranchId == fb);
        }
        if (activeOnly) query = query.Where(t => t.IsActive);

        var terminals = await query.OrderBy(t => t.Name).ToListAsync(ct);
        return terminals.Select(ToDto).ToList();
    }

    private static string ValidateName(string? name)
    {
        if (string.IsNullOrWhiteSpace(name))
            throw new AppException("Terminal name is required.");
        var trimmed = name.Trim();
        if (trimmed.Length > 50)
            throw new AppException("Terminal name must be 50 characters or fewer.");
        return trimmed;
    }

    private async Task<Terminal> GetOwnedAsync(Guid id, CancellationToken ct)
    {
        var terminal = await _db.Terminals
            .Include(t => t.Branch)
            .SingleOrDefaultAsync(t => t.Id == id && t.CompanyId == _currentUser.CompanyId && !t.IsDeleted, ct);
        return terminal ?? throw new AppException("Terminal not found.");
    }

    private static TerminalDto ToDto(Terminal t) => new(t.Id, t.BranchId, t.Branch.Name, t.Name, t.IsActive);
}