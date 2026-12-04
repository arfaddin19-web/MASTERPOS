using System.Text.RegularExpressions;
using MasterPOS.Application.Common;
using MasterPOS.Domain.Auth;
using MasterPOS.Domain.Common;
using MasterPOS.Domain.Core;
using MasterPOS.Infrastructure.Persistence;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;

namespace MasterPOS.Application.Settings;

public interface ISettingsPinService
{
    Task<SettingsPinStatusDto> GetStatusAsync(CancellationToken ct = default);
    Task VerifyAsync(VerifySettingsPinRequest request, CancellationToken ct = default);
    Task SetPinAsync(SetSettingsPinRequest request, CancellationToken ct = default);
}

/// <summary>
/// The company-wide Settings PIN. One hashed row per company: opening Settings
/// requires proving it, and only the current PIN holder (or, before any PIN
/// exists, a settings-capable user) can set or replace it. The hash is a
/// per-hash-salt PasswordHasher string and is never copied back to the client.
/// </summary>
public class SettingsPinService : ISettingsPinService
{
    private static readonly Regex DigitsOnly = new(@"^\d{4,8}$", RegexOptions.Compiled);

    private readonly MasterPosDbContext _db;
    private readonly ICurrentUserContext _currentUser;
    private readonly IPasswordHasher<User> _passwordHasher;
    private readonly IAuditLogger _auditLogger;

    public SettingsPinService(
        MasterPosDbContext db,
        ICurrentUserContext currentUser,
        IPasswordHasher<User> passwordHasher,
        IAuditLogger auditLogger)
    {
        _db = db;
        _currentUser = currentUser;
        _passwordHasher = passwordHasher;
        _auditLogger = auditLogger;
    }

    public async Task<SettingsPinStatusDto> GetStatusAsync(CancellationToken ct = default)
    {
        var configured = await _db.SettingsPins.AnyAsync(p => p.CompanyId == _currentUser.CompanyId, ct);
        return new SettingsPinStatusDto(configured);
    }

    public Task VerifyAsync(VerifySettingsPinRequest request, CancellationToken ct = default)
        => VerifyHashAsync(request.Pin, "Incorrect PIN.", "The Settings PIN is not set yet.", ct);

    public async Task SetPinAsync(SetSettingsPinRequest request, CancellationToken ct = default)
    {
        if (!DigitsOnly.IsMatch(request.NewPin))
            throw new AppException("The Settings PIN must be 4 to 8 digits.");

        var row = await _db.SettingsPins
            .SingleOrDefaultAsync(p => p.CompanyId == _currentUser.CompanyId, ct);

        if (row is null)
        {
            // First setup: no PIN exists yet, so there is nothing to prove a
            // change against — only a user who can edit settings should be
            // able to plant it (the owner, in practice).
            var user = await _db.Users
                .Include(u => u.Role).ThenInclude(r => r.Permissions)
                .SingleAsync(u => u.Id == _currentUser.UserId && !u.IsDeleted, ct);
            var canEditSettings = user.Role.Permissions.Any(p =>
                p.Feature == PermissionFeature.BusinessSetting && p.CanEdit);
            if (!canEditSettings)
                throw new AppException("Only a settings administrator can set the Settings PIN.");

            row = new SettingsPin
            {
                CompanyId = _currentUser.CompanyId,
                PinHash = _passwordHasher.HashPassword(new User(), request.NewPin),
                UpdatedAtUtc = DateTime.UtcNow,
                UpdatedByUserId = _currentUser.UserId,
            };
            _db.SettingsPins.Add(row);

            await _db.SaveChangesAsync(ct);
            await _auditLogger.LogAsync("Set", "Settings.Pin", row.Id, "set the Settings PIN", ct);
            return;
        }

        await VerifyHashAsync(
            request.CurrentPin ?? "",
            "Incorrect current PIN.",
            "The Settings PIN is not set yet.",
            ct);

        row.PinHash = _passwordHasher.HashPassword(new User(), request.NewPin);
        row.UpdatedAtUtc = DateTime.UtcNow;
        row.UpdatedByUserId = _currentUser.UserId;

        await _db.SaveChangesAsync(ct);
        await _auditLogger.LogAsync("Changed", "Settings.Pin", row.Id, "changed the Settings PIN", ct);
    }

    private async Task VerifyHashAsync(string pin, string wrongMessage, string missingMessage, CancellationToken ct)
    {
        var row = await _db.SettingsPins
            .SingleOrDefaultAsync(p => p.CompanyId == _currentUser.CompanyId, ct);
        if (row is null)
            throw new AppException(missingMessage);

        var result = _passwordHasher.VerifyHashedPassword(new User(), row.PinHash, pin);
        if (result == PasswordVerificationResult.Failed)
            throw new AppException(wrongMessage);
    }
}