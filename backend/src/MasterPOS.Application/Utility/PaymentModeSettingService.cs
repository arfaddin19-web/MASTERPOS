using MasterPOS.Application.Common;
using MasterPOS.Domain.Common;
using MasterPOS.Domain.Utility;
using MasterPOS.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace MasterPOS.Application.Utility;

public class PaymentModeSettingService : IPaymentModeSettingService
{
    private static readonly string[] AllModes = Enum.GetValues<PaymentMode>().Select(m => m.ToString()).ToArray();
    // Sensible defaults for a fresh install — the two universally-available
    // modes on, plus Room (the hotel folio charge: it costs nothing to offer
    // because the POS/canteen builds filter the chip out, and a hotel install
    // would otherwise have its flagship "charge to room" action switched off
    // out of the box). The rest are left for the admin to switch on once set up.
    private static readonly HashSet<string> DefaultEnabled = new() { nameof(PaymentMode.Cash), nameof(PaymentMode.Card), nameof(PaymentMode.RoomCharge) };

    private readonly MasterPosDbContext _db;
    private readonly ICurrentUserContext _currentUser;

    public PaymentModeSettingService(MasterPosDbContext db, ICurrentUserContext currentUser)
    {
        _db = db;
        _currentUser = currentUser;
    }

    public async Task<IReadOnlyList<PaymentModeSettingDto>> ListAsync(CancellationToken ct = default)
    {
        await EnsureSeededAsync(ct);
        var modes = await _db.PaymentModeSettings
            .Include(m => m.ChartOfAccount)
            .Where(m => m.CompanyId == _currentUser.CompanyId)
            .OrderBy(m => m.Code)
            .ToListAsync(ct);
        return modes.Select(ToDto).ToList();
    }

    public async Task<PaymentModeSettingDto> SetEnabledAsync(string code, SetPaymentModeEnabledRequest request, CancellationToken ct = default)
    {
        await EnsureSeededAsync(ct);
        var mode = await GetAsync(code, ct);
        mode.IsEnabled = request.IsEnabled;
        await _db.SaveChangesAsync(ct);
        return ToDto(mode);
    }

    public async Task<PaymentModeSettingDto> SetAccountAsync(string code, SetPaymentModeAccountRequest request, CancellationToken ct = default)
    {
        var mode = await GetAsync(code, ct);
        if (request.ChartOfAccountId is { } accountId)
        {
            var account = await _db.ChartOfAccounts.SingleOrDefaultAsync(
                a => a.Id == accountId && a.CompanyId == _currentUser.CompanyId, ct)
                ?? throw new AppException("Account not found in this company's chart of accounts.");
            if (account.IsGroup)
                throw new AppException("A group account cannot be a payment-mode ledger account.");
        }
        mode.ChartOfAccountId = request.ChartOfAccountId;
        await _db.SaveChangesAsync(ct);
        return ToDto(mode);
    }

    public async Task<PaymentModeSettingDto> CreateAsync(string code, CancellationToken ct = default)
    {
        var trimmed = code.Trim();
        if (trimmed.Length == 0)
            throw new AppException("Payment mode name cannot be empty.");
        if (trimmed.Length > 20)
            throw new AppException("Payment mode name must be 20 characters or fewer.");
        if (!trimmed.All(c => char.IsLetterOrDigit(c) || c == ' '))
            throw new AppException("Payment mode name can only contain letters, digits and spaces.");

        await EnsureSeededAsync(ct);
        var existing = await _db.PaymentModeSettings.AnyAsync(
            m => m.CompanyId == _currentUser.CompanyId && m.Code == trimmed, ct);
        if (existing)
            throw new AppException($"Payment mode '{trimmed}' already exists.");

        var mode = new PaymentModeSetting
        {
            CompanyId = _currentUser.CompanyId,
            Code = trimmed,
            IsEnabled = true,
            IsCustom = true,
        };
        _db.PaymentModeSettings.Add(mode);
        await _db.SaveChangesAsync(ct);
        return ToDto(mode);
    }

    public async Task DeleteAsync(string code, CancellationToken ct = default)
    {
        var mode = await GetAsync(code, ct);
        if (!mode.IsCustom)
            throw new AppException($"'{mode.Code}' is a built-in payment mode and cannot be removed.");
        _db.PaymentModeSettings.Remove(mode);
        await _db.SaveChangesAsync(ct);
    }

    public async Task<PaymentModeSettingDto> UpdateQrAsync(string code, UpdatePaymentModeQrRequest request, CancellationToken ct = default)
    {
        var mode = await GetAsync(code, ct);
        mode.IsDynamicQrEnabled = request.IsDynamicQrEnabled;
        mode.QrMerchantId = NullIfEmpty(request.QrMerchantId);
        mode.QrMerchantName = NullIfEmpty(request.QrMerchantName);
        mode.QrUsername = NullIfEmpty(request.QrUsername);
        mode.QrPassword = NullIfEmpty(request.QrPassword);
        mode.QrEnvironment = NullIfEmpty(request.QrEnvironment);
        mode.QrReturnUrl = NullIfEmpty(request.QrReturnUrl);
        // Secret key is write-only: a null payload preserves the saved value
        // (blank field = "keep it"), non-null (even "") overwrites or clears it.
        if (request.QrSecretKey is not null)
            mode.QrSecretKey = NullIfEmpty(request.QrSecretKey);
        await _db.SaveChangesAsync(ct);
        return ToDto(mode);
    }

    private async Task<PaymentModeSetting> GetAsync(string code, CancellationToken ct)
        => await _db.PaymentModeSettings.SingleOrDefaultAsync(
            m => m.CompanyId == _currentUser.CompanyId && m.Code == code, ct)
            ?? throw new AppException($"Unknown payment mode '{code}'.");

    private static string? NullIfEmpty(string? value)
        => string.IsNullOrWhiteSpace(value) ? null : value.Trim();

    private async Task EnsureSeededAsync(CancellationToken ct)
    {
        var existing = await _db.PaymentModeSettings
            .Where(m => m.CompanyId == _currentUser.CompanyId)
            .Select(m => m.Code)
            .ToListAsync(ct);
        var missing = AllModes.Except(existing);
        foreach (var code in missing)
            _db.PaymentModeSettings.Add(new PaymentModeSetting
            {
                CompanyId = _currentUser.CompanyId, Code = code, IsEnabled = DefaultEnabled.Contains(code),
            });
        if (existing.Count < AllModes.Length)
            await _db.SaveChangesAsync(ct);
    }

    private static PaymentModeSettingDto ToDto(PaymentModeSetting m) => new(
        m.Id, m.Code, m.IsEnabled, m.IsCustom,
        m.IsDynamicQrEnabled, m.QrMerchantId, m.QrMerchantName,
        m.QrUsername, m.QrPassword, m.QrEnvironment, m.QrReturnUrl,
        m.ChartOfAccountId, m.ChartOfAccount?.Name, m.QrSecretKey);
}
