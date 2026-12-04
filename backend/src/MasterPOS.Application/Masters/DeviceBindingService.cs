using MasterPOS.Application.Common;
using MasterPOS.Application.Settings;
using MasterPOS.Domain.Masters;
using MasterPOS.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace MasterPOS.Application.Masters;

public interface IDeviceBindingService
{
    /// <summary>The calling device's current binding, or null when this
    /// browser has never been registered (or sent no device header).</summary>
    Task<DeviceBindingDto?> GetCurrentAsync(CancellationToken ct = default);

    /// <summary>Locks the calling device to a terminal (first registration) or
    /// moves it to another one (re-register). The terminal must be active at
    /// the caller's branch.</summary>
    Task<DeviceBindingDto> BindAsync(BindDeviceRequest request, CancellationToken ct = default);

    /// <summary>Releases the calling device's lock so it can re-register —
    /// used when a PC is reassigned or retired.</summary>
    Task UnbindAsync(UnbindDeviceRequest request, CancellationToken ct = default);

    /// <summary>Every registered device on this company — the Settings →
    /// Terminals list an admin uses to see which PC is locked to which
    /// register and to release one remotely.</summary>
    Task<IReadOnlyList<DeviceBindingDto>> ListAsync(CancellationToken ct = default);

    /// <summary>Releases a SPECIFIC device (by binding id) from Settings, so
    /// a mis-registered counter can be fixed from the office instead of
    /// walking to it. Same PIN rule as re-binding.</summary>
    Task ReleaseAsync(Guid id, string? pin, CancellationToken ct = default);

    /// <summary>The enforcement hook: throws when this device is registered to
    /// terminal A but the caller tries to act as terminal B. No-ops when the
    /// device has no header (scripts/tests) or no binding (not yet registered)
    /// — those keep the legacy behaviour instead of being locked out.</summary>
    Task EnforceAsync(string? terminalName, CancellationToken ct = default);
}

/// <summary>
/// Device ↔ terminal registration. The POS used to treat the terminal as a
/// soft per-browser localStorage preference, so any machine could bill as any
/// register and two counters could both run as "Counter 1" — quietly mixing
/// two drawers in Day End. This service makes the mapping real: a device
/// registers once, and every session-open / bill-close is checked against the
/// binding server-side.
///
/// PIN rule: the FIRST device in a company registers freely (nobody to protect
/// yet, and the owner is standing at the counter). After that, re-binding or
/// unbinding requires the Settings PIN when one is configured — a cashier
/// can't walk up to a registered counter and re-point it at another register.
/// With no Settings PIN configured the action is allowed (same trust model as
/// Settings itself before a PIN exists) and the audit trail records it.
/// </summary>
public class DeviceBindingService : IDeviceBindingService
{
    private readonly MasterPosDbContext _db;
    private readonly ICurrentUserContext _currentUser;
    private readonly IDeviceContext _device;
    private readonly ISettingsPinService _pin;
    private readonly IAuditLogger _auditLogger;

    public DeviceBindingService(MasterPosDbContext db, ICurrentUserContext currentUser,
        IDeviceContext device, ISettingsPinService pin, IAuditLogger auditLogger)
    {
        _db = db;
        _currentUser = currentUser;
        _device = device;
        _pin = pin;
        _auditLogger = auditLogger;
    }

    public async Task<DeviceBindingDto?> GetCurrentAsync(CancellationToken ct = default)
    {
        var deviceId = RequireDeviceId();
        var binding = await FindAsync(deviceId, ct);
        return binding is null ? null : ToDto(binding);
    }

    public async Task<DeviceBindingDto> BindAsync(BindDeviceRequest request, CancellationToken ct = default)
    {
        var deviceId = RequireDeviceId();
        var terminalName = ValidateTerminalName(request.TerminalName);

        var branchId = _currentUser.BranchId
            ?? await _db.Branches
                .Where(b => b.CompanyId == _currentUser.CompanyId)
                .OrderBy(b => b.Name)
                .Select(b => (Guid?)b.Id)
                .FirstOrDefaultAsync(ct)
            ?? throw new AppException("No branch is assigned to register a device.");

        var known = await _db.Terminals.AnyAsync(
            t => t.CompanyId == _currentUser.CompanyId && t.BranchId == branchId
                && t.Name == terminalName && t.IsActive && !t.IsDeleted, ct);
        if (!known)
            throw new AppException(
                $"'{terminalName}' is not an active terminal at this branch. Add it under Settings → Terminals first.");

        var existing = await FindAsync(deviceId, ct);
        var isFirstDevice = !await _db.DeviceBindings
            .AnyAsync(b => b.CompanyId == _currentUser.CompanyId && !b.IsDeleted, ct);

        // Moving an already-registered device (or registering a second one)
        // is a privileged action — the first device in the company is free.
        var changing = existing is null ? !isFirstDevice
            : existing.TerminalName != terminalName;
        if (changing)
            await RequirePinAsync(request.Pin, ct);

        if (existing is null)
        {
            existing = new DeviceBinding
            {
                CompanyId = _currentUser.CompanyId,
                BranchId = branchId,
                DeviceId = deviceId,
                TerminalName = terminalName,
            };
            _db.DeviceBindings.Add(existing);
            await _db.SaveChangesAsync(ct);
            await _auditLogger.LogAsync("Registered", "Masters.DeviceBindings", existing.Id,
                $"device {ShortDevice(deviceId)} registered to '{terminalName}'", ct);
        }
        else if (existing.TerminalName != terminalName)
        {
            var from = existing.TerminalName;
            existing.TerminalName = terminalName;
            existing.BranchId = branchId;
            await _db.SaveChangesAsync(ct);
            await _auditLogger.LogAsync("Rebound", "Masters.DeviceBindings", existing.Id,
                $"device {ShortDevice(deviceId)} moved from '{from}' to '{terminalName}'", ct);
        }

        return ToDto(existing);
    }

    public async Task UnbindAsync(UnbindDeviceRequest request, CancellationToken ct = default)
    {
        var deviceId = RequireDeviceId();
        var existing = await FindAsync(deviceId, ct)
            ?? throw new AppException("This device is not registered.");

        await RequirePinAsync(request.Pin, ct);

        existing.IsDeleted = true;
        await _db.SaveChangesAsync(ct);
        await _auditLogger.LogAsync("Unregistered", "Masters.DeviceBindings", existing.Id,
            $"device {ShortDevice(deviceId)} released from '{existing.TerminalName}'", ct);
    }

    public async Task<IReadOnlyList<DeviceBindingDto>> ListAsync(CancellationToken ct = default)
    {
        var rows = await _db.DeviceBindings
            .Where(b => b.CompanyId == _currentUser.CompanyId && !b.IsDeleted)
            .OrderBy(b => b.TerminalName)
            .ThenBy(b => b.CreatedAtUtc)
            .ToListAsync(ct);
        return rows.Select(ToDto).ToList();
    }

    public async Task ReleaseAsync(Guid id, string? pin, CancellationToken ct = default)
    {
        var binding = await _db.DeviceBindings
            .SingleOrDefaultAsync(b => b.Id == id && b.CompanyId == _currentUser.CompanyId && !b.IsDeleted, ct)
            ?? throw new AppException("Device binding not found.");

        await RequirePinAsync(pin, ct);

        binding.IsDeleted = true;
        await _db.SaveChangesAsync(ct);
        await _auditLogger.LogAsync("Unregistered", "Masters.DeviceBindings", binding.Id,
            $"device {ShortDevice(binding.DeviceId)} released from '{binding.TerminalName}' (from Settings)", ct);
    }

    public async Task EnforceAsync(string? terminalName, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(terminalName))
            return;
        var deviceId = _device.DeviceId;
        if (string.IsNullOrWhiteSpace(deviceId))
            return; // no header → script/test/stale build: legacy path

        var binding = await FindAsync(deviceId, ct);
        if (binding is null)
            return; // not registered yet → the POS gate handles it, not this check

        var requested = terminalName.Trim();
        if (string.Equals(binding.TerminalName, requested, StringComparison.OrdinalIgnoreCase))
            return;

        throw new AppException(
            $"This device is registered as '{binding.TerminalName}' and can't bill as '{requested}'. " +
            $"Open the session on '{binding.TerminalName}' instead. If this counter moved, release this " +
            "device under Settings → Terminals and register it again.");
    }

    /// <summary>The device header is the whole key of this feature — without
    /// it there is nothing to bind, so a binding call fails fast with a clear
    /// message rather than silently creating an unmatchable row.</summary>
    private string RequireDeviceId()
        => _device.DeviceId
           ?? throw new AppException("This browser sent no device identity — reload the page and try again.");

    private Task<DeviceBinding?> FindAsync(string deviceId, CancellationToken ct)
        => _db.DeviceBindings.SingleOrDefaultAsync(
            b => b.CompanyId == _currentUser.CompanyId && b.DeviceId == deviceId && !b.IsDeleted, ct);

    /// <summary>Re-binding/unbinding needs the Settings PIN once the company
    /// has any registered device and a PIN is configured. No PIN configured →
    /// allowed (Settings' own trust model); wrong/missing PIN → AppException
    /// with the PIN service's message.</summary>
    private async Task RequirePinAsync(string? pin, CancellationToken ct)
    {
        var status = await _pin.GetStatusAsync(ct);
        if (!status.Configured)
            return;
        await _pin.VerifyAsync(new Settings.VerifySettingsPinRequest(pin ?? ""), ct);
    }

    private static string ValidateTerminalName(string? name)
    {
        if (string.IsNullOrWhiteSpace(name))
            throw new AppException("Pick a terminal to register this device to.");
        var trimmed = name.Trim();
        if (trimmed.Length > 50)
            throw new AppException("Terminal name must be 50 characters or fewer.");
        return trimmed;
    }

    /// <summary>Device ids are shown truncated in the audit log — the full UUID
    /// is machine-readable noise, the prefix is enough to tell two PCs apart.</summary>
    private static string ShortDevice(string deviceId)
        => deviceId.Length <= 8 ? deviceId : deviceId[..8] + "…";

    private static DeviceBindingDto ToDto(DeviceBinding b)
        => new(b.Id, b.BranchId, b.DeviceId, b.TerminalName, b.CreatedAtUtc);
}