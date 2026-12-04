using MasterPOS.Application.Common;
using MasterPOS.Domain.Masters;
using MasterPOS.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace MasterPOS.Application.Masters;

public class LoyaltySettingsService : ILoyaltySettingsService
{
    private readonly MasterPosDbContext _db;
    private readonly ICurrentUserContext _currentUser;

    public LoyaltySettingsService(MasterPosDbContext db, ICurrentUserContext currentUser)
    {
        _db = db;
        _currentUser = currentUser;
    }

    public async Task<LoyaltySettingsDto> GetAsync(CancellationToken ct = default)
        => ToDto(await GetOrCreateAsync(ct));

    public async Task<LoyaltySettingsDto> UpdateAsync(UpdateLoyaltySettingsRequest request, CancellationToken ct = default)
    {
        ValidateRate(request.SilverEarnRate, "Silver earn rate");
        ValidateRate(request.GoldEarnRate, "Gold earn rate");
        ValidateRate(request.PlatinumEarnRate, "Platinum earn rate");
        ValidateRate(request.SilverRedeemRsPerPoint, "Silver redeem value per point");
        ValidateRate(request.GoldRedeemRsPerPoint, "Gold redeem value per point");
        ValidateRate(request.PlatinumRedeemRsPerPoint, "Platinum redeem value per point");

        var settings = await GetOrCreateAsync(ct);
        settings.SilverEarnRate = request.SilverEarnRate;
        settings.GoldEarnRate = request.GoldEarnRate;
        settings.PlatinumEarnRate = request.PlatinumEarnRate;
        settings.SilverRedeemRsPerPoint = request.SilverRedeemRsPerPoint;
        settings.GoldRedeemRsPerPoint = request.GoldRedeemRsPerPoint;
        settings.PlatinumRedeemRsPerPoint = request.PlatinumRedeemRsPerPoint;
        await _db.SaveChangesAsync(ct);

        return ToDto(settings);
    }

    private static void ValidateRate(decimal value, string label)
    {
        if (value <= 0)
            throw new AppException($"{label} must be greater than zero.");
    }

    private async Task<LoyaltySettings> GetOrCreateAsync(CancellationToken ct)
    {
        var settings = await _db.LoyaltySettings.SingleOrDefaultAsync(
            s => s.CompanyId == _currentUser.CompanyId && !s.IsDeleted, ct);
        if (settings is not null) return settings;

        // No explicit "initialize" step — the first GET (or PUT) for a company
        // just creates the defaults-only row. Mirrors PayrollSettings.
        settings = new LoyaltySettings { CompanyId = _currentUser.CompanyId };
        _db.LoyaltySettings.Add(settings);
        await _db.SaveChangesAsync(ct);
        return settings;
    }

    private static LoyaltySettingsDto ToDto(LoyaltySettings s) => new(
        s.SilverEarnRate, s.GoldEarnRate, s.PlatinumEarnRate,
        s.SilverRedeemRsPerPoint, s.GoldRedeemRsPerPoint, s.PlatinumRedeemRsPerPoint);
}