using MasterPOS.Application.Common;
using MasterPOS.Domain.Common;
using MasterPOS.Domain.Core;
using MasterPOS.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace MasterPOS.Application.Settings;

public interface ICompanyProfileService
{
    /// <summary>Null when the caller's company no longer exists (a dead
    /// session after a database swap) — the controller answers 401 so the
    /// client clears it instead of rendering a 500.</summary>
    Task<CompanyProfileDto?> GetAsync(CancellationToken ct = default);
    Task<CompanyProfileDto> UpdateAsync(UpdateCompanyProfileRequest request, CancellationToken ct = default);
}

public class CompanyProfileService : ICompanyProfileService
{
    private readonly MasterPosDbContext _db;
    private readonly ICurrentUserContext _currentUser;
    private readonly IAuditLogger _auditLogger;

    public CompanyProfileService(MasterPosDbContext db, ICurrentUserContext currentUser, IAuditLogger auditLogger)
    {
        _db = db;
        _currentUser = currentUser;
        _auditLogger = auditLogger;
    }

    public async Task<CompanyProfileDto?> GetAsync(CancellationToken ct = default)
    {
        // SingleOrDefault + null: a valid token whose company is gone (the
        // database was swapped under a live session) must NOT surface as an
        // unhandled 500 — the controller maps null to 401 and the client
        // drops the stale session.
        var company = await _db.Companies.SingleOrDefaultAsync(c => c.Id == _currentUser.CompanyId, ct);
        if (company is null) return null;
        var branch = await _db.Branches.SingleAsync(
            b => b.CompanyId == company.Id && b.IsPrimary && !b.IsDeleted, ct);
        return ToDto(company, branch);
    }

    public async Task<CompanyProfileDto> UpdateAsync(UpdateCompanyProfileRequest request, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(request.CompanyName))
            throw new AppException("Company name is required.");
        if (string.IsNullOrWhiteSpace(request.BranchName))
            throw new AppException("Branch name is required.");
        if (!Enum.TryParse<BusinessType>(request.BusinessType, ignoreCase: true, out var businessType))
            throw new AppException($"Unknown business type '{request.BusinessType}'.");
        if (!Enum.TryParse<TaxRegistrationType>(request.TaxRegistrationType, ignoreCase: true, out var taxRegType))
            throw new AppException($"Unknown tax registration type '{request.TaxRegistrationType}'.");
        if (request.VatRatePercent < 0)
            throw new AppException("VAT rate cannot be negative.");

        var company = await _db.Companies.SingleAsync(c => c.Id == _currentUser.CompanyId, ct);
        var branch = await _db.Branches.SingleAsync(
            b => b.CompanyId == company.Id && b.IsPrimary && !b.IsDeleted, ct);

        company.Name = request.CompanyName.Trim();
        company.RegisteredName = string.IsNullOrWhiteSpace(request.RegisteredName) ? null : request.RegisteredName.Trim();
        company.BusinessType = businessType;
        company.TaxRegistrationType = taxRegType;

        // One tax registration number: PAN registration means only PAN bills
        // are issued and the VAT rate is zero; VAT registration keeps the
        // operator PAN-bill toggle. The other column is cleared on save.
        company.PanNumber = taxRegType == TaxRegistrationType.Pan
            ? string.IsNullOrWhiteSpace(request.PanNumber) ? null : request.PanNumber.Trim()
            : null;
        company.VatRegistrationNumber = taxRegType == TaxRegistrationType.Vat ? request.VatRegistrationNumber : null;
        company.VatRatePercent = taxRegType == TaxRegistrationType.Pan ? 0m : request.VatRatePercent;
        company.PanBillEnabled = taxRegType == TaxRegistrationType.Pan ? false : request.PanBillEnabled;

        company.PayrollEnabled = request.PayrollEnabled;
        company.TdsEnabled = request.TdsEnabled;
        company.BillingEnabled = request.BillingEnabled;
        company.BillPrintingEnabled = request.BillPrintingEnabled;
        company.AutoGenerateItemCode = request.AutoGenerateItemCode;
        company.AllowNegativeStock = request.AllowNegativeStock;
        company.KitchenDisplayEnabled = request.KitchenDisplayEnabled;
        company.HasBranches = request.HasBranches;

        // Hotel billing (null = leave unchanged, so a save from a build that
        // predates these fields cannot wipe them).
        if (request.ServiceChargePercent is { } serviceCharge)
        {
            if (serviceCharge < 0m || serviceCharge > 100m)
                throw new AppException("Service charge must be between 0 and 100 percent.");
            company.ServiceChargePercent = Math.Round(serviceCharge, 2);
        }
        if (request.MinibarCheckRequired is { } minibarCheck)
            company.MinibarCheckRequired = minibarCheck;

        // Website heading module toggle (Settings → Modules): controls only
        // the nav visibility, never the web-ordering server config.
        company.WebsiteEnabled = request.WebsiteEnabled;

        // CBMS (IRD e-billing) credentials. A blank password in the request
        // keeps whatever is stored — the GET never round-trips it.
        company.CbmsEnabled = request.CbmsEnabled;
        company.CbmsSellerPan = string.IsNullOrWhiteSpace(request.CbmsSellerPan) ? null : request.CbmsSellerPan.Trim();
        company.CbmsUsername = string.IsNullOrWhiteSpace(request.CbmsUsername) ? null : request.CbmsUsername.Trim();
        if (!string.IsNullOrWhiteSpace(request.CbmsPassword))
            company.CbmsPassword = request.CbmsPassword.Trim();

        branch.Name = request.BranchName.Trim();
        branch.City = request.City;
        branch.Address = request.Address;
        branch.Phone = request.Phone;

        await _db.SaveChangesAsync(ct);
        await _auditLogger.LogAsync("Updated", "Settings.CompanyProfile", company.Id, "updated business profile", ct);
        return ToDto(company, branch);
    }

    private static CompanyProfileDto ToDto(Company company, Branch branch) => new(
        company.Id,
        company.Name,
        company.BusinessType.ToString(),
        company.TaxRegistrationType.ToString(),
        company.VatRegistrationNumber,
        company.VatRatePercent,
        company.PanBillEnabled,
        company.PayrollEnabled,
        company.AutoGenerateItemCode,
        company.RegisteredName,
        company.PanNumber,
        company.TdsEnabled,
        company.BillingEnabled,
        company.BillPrintingEnabled,
        branch.Id,
        branch.Name,
        branch.City,
        branch.Address,
        branch.Phone,
        company.HasBranches,
        company.CbmsEnabled,
        company.CbmsSellerPan,
        company.CbmsUsername,
        !string.IsNullOrWhiteSpace(company.CbmsPassword),
        company.AllowNegativeStock,
        company.KitchenDisplayEnabled,
        company.ServiceChargePercent,
        company.MinibarCheckRequired,
        company.WebsiteEnabled);
}