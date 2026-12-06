using MasterPOS.Application.Auth;
using MasterPOS.Application.Accounting;
using MasterPOS.Application.Common;
using MasterPOS.Domain.Auth;
using MasterPOS.Domain.Common;
using MasterPOS.Domain.Core;
using MasterPOS.Domain.Hotel;
using MasterPOS.Domain.Utility;
using MasterPOS.Infrastructure.Persistence;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;

namespace MasterPOS.Application.Setup;

/// <summary>
/// Drives the First-Time Setup wizard. One local install = exactly one
/// Company (see Company's class remarks), so this can run exactly once —
/// a second call is rejected outright rather than creating a duplicate.
/// </summary>
public class SetupService : ISetupService
{
    private readonly MasterPosDbContext _db;
    private readonly IPasswordHasher<User> _passwordHasher;

    public SetupService(MasterPosDbContext db, IPasswordHasher<User> passwordHasher)
    {
        _db = db;
        _passwordHasher = passwordHasher;
    }

    public async Task<SetupStatusResponse> GetStatusAsync(CancellationToken ct = default)
    {
        var exists = await _db.Companies.AnyAsync(ct);
        return new SetupStatusResponse(exists);
    }

    public async Task<LocalOrgInfo?> GetLocalOrgAsync(CancellationToken ct = default)
    {
        // Two counts, not FirstOrDefault: a guess here would pre-fill the
        // login form with an org code that may belong to someone else. The
        // count is fetched first so a large Companies table is never fully
        // materialised just to decide there is more than one.
        var count = await _db.Companies.CountAsync(ct);
        if (count != 1) return null;

        var only = await _db.Companies
            .Select(c => new { c.Slug, c.Name })
            .SingleAsync(ct);

        // The NAME is reported even when the code is missing: an install set
        // up before 11/21/2026 has Companies.Slug = NULL, and the login line
        // can still say whose workspace this is. Only the slug is optional —
        // Cloud login still requires one of its own (CloudTenantResolver),
        // which is exactly why a NULL slug is a pre-slug-era LOCAL install
        // and not something this method has to repair.
        return new LocalOrgInfo(only.Slug, only.Name);
    }

    public async Task<SetupCompanyResponse> CompleteSetupAsync(SetupCompanyRequest request, CancellationToken ct = default)
    {
        if (await _db.Companies.AnyAsync(ct))
            throw new AppException("Setup has already been completed on this install.");

        // Org code: derived when the caller didn't supply one (the SPA's
        // wizard never does). This guard means setup only ever runs on an
        // EMPTY database, so a derived code can never collide with an
        // existing one — no uniqueness check needed on this path.
        var slug = request.Slug is null
            ? DeriveSlug(request.CompanyName)
            : NormalizeExplicitSlug(request.Slug);

        return await CreateCompanyAsync(request, slug, ct);
    }

    public async Task<SetupCompanyResponse> OnboardCompanyAsync(OnboardCompanyRequest request, CancellationToken ct = default)
    {
        var slug = NormalizeExplicitSlug(request.Slug);
        if (await _db.Companies.AnyAsync(c => c.Slug == slug, ct))
            throw new AppException($"The organisation code '{slug}' is already in use.");

        // Everything the wizard asks for but a provisioning caller does not
        // know falls back to the wizard's OWN defaults (SetupPage initialForm):
        // all four module toggles on, VAT at 13%, no PAN, no city/address.
        // BranchName defaults to "Main Branch"; PaymentModes and Printers are
        // null, which the shared body already treats as "none" — payment modes
        // lazy-seed on first Settings visit (PaymentModeSettingService) and a
        // Cloud tenant has no local printers to declare yet (Phase 3 agent).
        var setupRequest = new SetupCompanyRequest(
            CompanyName: request.CompanyName,
            RegisteredName: null,
            BusinessType: request.BusinessType,
            PanNumber: null,
            TaxRegistrationType: request.TaxRegistrationType,
            VatRegistrationNumber: null,
            VatRatePercent: request.VatRatePercent,
            PayrollEnabled: true,
            TdsEnabled: true,
            BillingEnabled: true,
            BillPrintingEnabled: true,
            BranchName: request.BranchName ?? "Main Branch",
            City: null,
            Address: null,
            Phone: null,
            PaymentModes: null,
            Printers: null,
            AdminFullName: request.AdminFullName,
            AdminUsername: request.AdminUsername,
            AdminPassword: request.AdminPassword,
            AdminEmail: request.AdminEmail);

        return await CreateCompanyAsync(setupRequest, slug, ct);
    }

    /// <summary>
    /// Hotel (HMS) starter data — the three masters every other hotel master
    /// hangs off: a base currency, a guest category priced in it, and a default
    /// rate plan for that category. Without them a fresh company opens the hotel
    /// screens to a dead end (no currency → no guest category → no rate plan →
    /// a booking cannot be priced), which is the first-run friction every
    /// competitor avoids by seeding.
    ///
    /// Only ever called during provisioning, on tables that are empty for the
    /// company being created, so it cannot double-seed or touch an existing
    /// tenant. Rates are deliberately NOT seeded: they are per room type, and a
    /// room type does not exist yet — the operator adds them in Rate Plans.
    /// </summary>
    private async Task SeedHotelDefaultsAsync(Guid companyId, Guid branchId, CancellationToken ct)
    {
        if (await _db.HotelCurrencies.AnyAsync(c => c.CompanyId == companyId, ct))
            return;

        var currency = new Currency
        {
            Id = Guid.NewGuid(),
            CompanyId = companyId,
            Code = "NPR",
            Name = "Nepalese Rupee",
            Symbol = "Rs",
            DecimalPlaces = 2,
            IsBaseCurrency = true,
            IsActive = true,
        };
        _db.HotelCurrencies.Add(currency);

        var category = new GuestCategory
        {
            Id = Guid.NewGuid(),
            CompanyId = companyId,
            Name = "Standard",
            CurrencyId = currency.Id,
            IsActive = true,
        };
        _db.GuestCategories.Add(category);

        _db.RatePlans.Add(new RatePlan
        {
            Id = Guid.NewGuid(),
            CompanyId = companyId,
            BranchId = branchId,
            Name = "Standard Plan",
            GuestCategoryId = category.Id,
            IsDefault = true,
            IsActive = true,
        });
    }

    /// <summary>
    /// The shared provisioning body — everything a new company needs, used by
    /// BOTH the one-shot wizard and repeatable Cloud onboarding so the two
    /// can never drift apart (a seed added here reaches both callers).
    /// Validation lives here too, so both paths reject the same bad input.
    /// </summary>
    private async Task<SetupCompanyResponse> CreateCompanyAsync(
        SetupCompanyRequest request, string slug, CancellationToken ct)
    {
        if (!Enum.TryParse<BusinessType>(request.BusinessType, ignoreCase: true, out var businessType))
            throw new AppException($"Unknown business type '{request.BusinessType}'.");

        if (!Enum.TryParse<TaxRegistrationType>(request.TaxRegistrationType, ignoreCase: true, out var taxRegType))
            throw new AppException($"Unknown tax registration type '{request.TaxRegistrationType}'.");

        if (request.VatRatePercent < 0)
            throw new AppException("VAT rate cannot be negative.");

        var modes = request.PaymentModes ?? Array.Empty<SetupPaymentModeRequest>();
        foreach (var mode in modes)
        {
            if (!Enum.TryParse<PaymentMode>(mode.Code, ignoreCase: true, out var paymentMode) ||
                !Enum.IsDefined(paymentMode))
                throw new AppException($"Unknown payment mode '{mode.Code}'.");
        }
        var printers = request.Printers ?? Array.Empty<SetupPrinterRequest>();
        foreach (var printer in printers)
        {
            if (string.IsNullOrWhiteSpace(printer.Name))
                throw new AppException("Printer name is required.");
            if (!Enum.TryParse<PrinterType>(printer.PrinterType, ignoreCase: true, out _))
                throw new AppException($"Unknown printer type '{printer.PrinterType}'.");
            if (printer.Station != null && !Enum.TryParse<KotStation>(printer.Station, ignoreCase: true, out _))
                throw new AppException($"Unknown KOT station '{printer.Station}'.");
        }

        await using var tx = await _db.Database.BeginTransactionAsync(ct);

        // One tax registration number: with PAN registration the business may
        // only issue PAN bills and VAT is zero; with VAT the PAN bill toggle
        // decides whether operators may also issue abbreviated (PAN) invoices.
        var vatRate = taxRegType == TaxRegistrationType.Pan ? 0m : request.VatRatePercent;
        var panBillEnabled = taxRegType == TaxRegistrationType.Pan ? false : request.PanBillEnabled;

        var company = new Company
        {
            Id = Guid.NewGuid(),
            Name = request.CompanyName,
            Slug = slug,
            RegisteredName = request.RegisteredName,
            BusinessType = businessType,
            PanNumber = taxRegType == TaxRegistrationType.Pan ? request.PanNumber : null,
            TaxRegistrationType = taxRegType,
            VatRegistrationNumber = taxRegType == TaxRegistrationType.Vat ? request.VatRegistrationNumber : null,
            VatRatePercent = vatRate,
            PanBillEnabled = panBillEnabled,
            PayrollEnabled = request.PayrollEnabled,
            TdsEnabled = request.TdsEnabled,
            BillingEnabled = request.BillingEnabled,
            BillPrintingEnabled = request.BillPrintingEnabled,
        };
        _db.Companies.Add(company);

        var branch = new Branch
        {
            Id = Guid.NewGuid(),
            Company = company,
            Name = request.BranchName,
            City = request.City,
            Address = request.Address,
            Phone = request.Phone,
            IsPrimary = true,
        };
        _db.Branches.Add(branch);

        foreach (var mode in modes)
        {
            // Canonical enum-name code (e.g. 'ESewa', never the client's
            // casing) so EnsureSeededAsync's AllModes dedupe doesn't later
            // create a duplicate row for the same mode.
            var code = Enum.Parse<PaymentMode>(mode.Code, ignoreCase: true).ToString();
            _db.PaymentModeSettings.Add(new PaymentModeSetting
            {
                CompanyId = company.Id,
                Code = code,
                IsEnabled = mode.IsEnabled,
            });
        }
        foreach (var printer in printers)
        {
            if (!Enum.TryParse<PrinterType>(printer.PrinterType, ignoreCase: true, out var printerType))
                continue;
            KotStation? station = null;
            if (printer.Station != null && Enum.TryParse<KotStation>(printer.Station, ignoreCase: true, out var parsed))
                station = parsed;
            _db.Printers.Add(new Printer
            {
                CompanyId = company.Id,
                BranchId = branch.Id,
                Name = printer.Name.Trim(),
                PrinterType = printerType,
                Station = station,
                ConnectionInfo = printer.ConnectionInfo,
                IsEnabled = printer.IsEnabled,
            });
        }

        // Seed the default print-format profiles so every document type has a
        // sensible starting point; the provider tunes them under
        // Utilities → Print Format (must mirror PrintFormatService.DefaultFor).
        foreach (var documentType in PrintDocumentType.All)
        {
            _db.PrintFormatSettings.Add(new PrintFormatSetting
            {
                CompanyId = company.Id,
                DocumentType = documentType,
                Format = documentType switch
                {
                    PrintDocumentType.PurchaseInvoice or PrintDocumentType.PurchaseReturn or
                    PrintDocumentType.StockTransfer or PrintDocumentType.OpeningStock or
                    PrintDocumentType.Journal or PrintDocumentType.Payment => "A4",
                    _ => "Thermal",
                },
            });
        }

        // Hotel starter data (currency → guest category → default rate plan),
        // so a new tenant can take a booking on day one.
        await SeedHotelDefaultsAsync(company.Id, branch.Id, ct);

        var adminRole = new Role
        {
            Company = company,
            Name = "Admin",
            IsSystemRole = true,
        };
        foreach (var feature in PermissionFeatures.All)
        {
            adminRole.Permissions.Add(new RolePermission
            {
                Role = adminRole,
                Feature = feature,
                CanView = true,
                CanCreate = true,
                CanEdit = true,
                CanDelete = true,
                CanPrint = true,
                CanApprove = true,
            });
        }
        adminRole.BillingPolicy = new RoleBillingPolicy
        {
            Role = adminRole,
            AllowCancelSale = true,
            AllowStaffCredit = true,
            AllowFreeItem = true,
            AllowCredit = true,
        };
        _db.Roles.Add(adminRole);

        // Seed the cafe floor/counter roles so a new company starts with a
        // waiter who can only take/manage orders and a cashier who can also
        // settle bills. Idempotent by construction — this is brand-new
        // company data.
        await DefaultRolesService.EnsureDefaultRolesAsync(_db, company.Id, ct);

        var adminUser = new User
        {
            Company = company,
            Role = adminRole,
            DefaultBranch = branch,
            FullName = request.AdminFullName,
            Username = request.AdminUsername,
            Email = request.AdminEmail,
            IsActive = true,
        };
        // PasswordHasher only reads the entity for its salt/algorithm
        // context — it never touches PasswordHash itself, so hashing
        // before the field is set is safe.
        adminUser.PasswordHash = _passwordHasher.HashPassword(adminUser, request.AdminPassword);
        _db.Users.Add(adminUser);

        // A fresh company gets its two standard fiscal years (used by every
        // document-numbering flow) so the first bill never hits "no fiscal
        // year defined".
        _db.FiscalYears.Add(new FiscalYear
        {
            CompanyId = company.Id,
            Label = "83/84",
            StartDate = new DateOnly(2026, 7, 17),
            EndDate = new DateOnly(2027, 7, 16),
            IsCurrent = true,
        });
        _db.FiscalYears.Add(new FiscalYear
        {
            CompanyId = company.Id,
            Label = "84/85",
            StartDate = new DateOnly(2027, 7, 17),
            EndDate = new DateOnly(2028, 7, 16),
            IsCurrent = false,
        });

        // A fresh company ships with the standard chart of accounts so the
        // Accounts section is ready the moment first-time setup completes —
        // no manual "seed defaults" step (and no Reset button that could
        // wipe a chart the business has already tailored).
        await DefaultChartOfAccounts.SeedAsync(_db, company.Id, branch.Id, ct);

        await _db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);

        return new SetupCompanyResponse(company.Id, branch.Id, adminUser.Id, adminRole.Id, slug);
    }

    /// <summary>
    /// Normalises a caller-supplied org code and insists it is usable.
    ///
    /// Trimmed and lowercased rather than rejected when uppercase: the login
    /// side (<c>CloudTenantResolver</c>) lowercases the incoming code too, so
    /// both ends converge on the same value and what this returns is exactly
    /// what the tenant will type to get in. The shape rule mirrors that
    /// resolver's expectations — the code must be non-empty after trimming,
    /// at most the column's 50 chars, and made only of lowercase letters,
    /// digits and single hyphens, starting and ending alphanumeric (so it can
    /// never be blank, contain whitespace a user could not type, or begin/end
    /// with a stray hyphen).
    /// </summary>
    private static string NormalizeExplicitSlug(string raw)
    {
        var slug = raw.Trim().ToLowerInvariant();
        if (slug.Length == 0 || slug.Length > 50)
            throw new AppException("Organisation code must be 1-50 characters.");
        if (!System.Text.RegularExpressions.Regex.IsMatch(slug, "^[a-z0-9]+(-[a-z0-9]+)*$"))
            throw new AppException(
                "Organisation code may use only lowercase letters, digits and hyphens, " +
                "and must start and end with a letter or digit.");
        return slug;
    }

    /// <summary>
    /// Derives an org code from the company name for callers that do not
    /// supply one — the SPA's wizard never does, and a fresh Cloud database
    /// runs that wizard first, so WITHOUT this a Cloud tenant could be created
    /// with no slug at all and then be unable to log in (Cloud login REQUIRES
    /// the org code). Lowercase, runs of non-alphanumerics collapse to a
    /// single hyphen, ends trimmed, capped at the column width.
    ///
    /// Empty after normalisation (a name of only symbols) is rejected rather
    /// than defaulted: a company that cannot be logged into must not be
    /// created silently.
    /// </summary>
    private static string DeriveSlug(string companyName)
    {
        var chars = companyName.Trim().ToLowerInvariant()
            .Select(c => char.IsLetterOrDigit(c) && c <= 'z' ? c : '-')
            .ToArray();

        var slug = string.Join("-", new string(chars).Split('-', StringSplitOptions.RemoveEmptyEntries));
        if (slug.Length > 50)
            slug = slug[..50].TrimEnd('-');

        if (slug.Length == 0)
            throw new AppException(
                "Company name must contain at least one letter or digit to derive the " +
                "organisation code this tenant logs in with.");

        return slug;
    }
}
