namespace MasterPOS.Application.Settings;

/// <summary>
/// The editable Business Profile — company-level fields (name, business
/// type, tax registration, payroll toggle) plus the primary branch's
/// address/contact details. Mirrors what First-Time Setup captured; unlike
/// setup, this can be changed any time from Settings → Business Profile.
/// Receipt / KOT paper layout is configured separately under
/// Utilities → Print Format, not here.
/// </summary>
/// <param name="BusinessType">Enum member name: "Cafe" or "Trading".</param>
/// <param name="TaxRegistrationType">Enum member name: "Vat" or "Pan".</param>
public record CompanyProfileDto(
    Guid CompanyId,
    string CompanyName,
    string BusinessType,
    string TaxRegistrationType,
    string? VatRegistrationNumber,
    decimal VatRatePercent,
    bool PanBillEnabled,
    bool PayrollEnabled,
    bool AutoGenerateItemCode,
    string? RegisteredName,
    string? PanNumber,
    bool TdsEnabled,
    bool BillingEnabled,
    bool BillPrintingEnabled,
    Guid BranchId,
    string BranchName,
    string? City,
    string? Address,
    string? Phone,
    bool HasBranches = true,
    bool CbmsEnabled = false,
    string? CbmsSellerPan = null,
    string? CbmsUsername = null,
    bool CbmsPasswordConfigured = false,
    bool AllowNegativeStock = false,
    bool KitchenDisplayEnabled = true,
    decimal ServiceChargePercent = 0,
    bool MinibarCheckRequired = false,
    bool WebsiteEnabled = true);

/// <summary>One printable document's print-format profile (Utilities → Print Format).</summary>
/// <param name="DocumentType">One of <see cref="MasterPOS.Domain.Core.PrintDocumentType"/> names.</param>
/// <param name="Format">"Thermal" (80mm) or "A4".</param>
public record PrintFormatSettingDto(
    string DocumentType,
    string Format,
    bool ShowPhone,
    bool ShowAddress,
    bool ShowVat,
    bool ShowPan,
    string? FooterText);

public record UpsertPrintFormatRequest(
    string DocumentType,
    string Format,
    bool ShowPhone,
    bool ShowAddress,
    bool ShowVat,
    bool ShowPan,
    string? FooterText);

public record UpdateCompanyProfileRequest(
    string CompanyName,
    string BusinessType,
    string TaxRegistrationType,
    string? VatRegistrationNumber,
    decimal VatRatePercent,
    bool PayrollEnabled,
    bool AutoGenerateItemCode,
    string? RegisteredName,
    string? PanNumber,
    bool TdsEnabled,
    bool BillingEnabled,
    bool BillPrintingEnabled,
    string BranchName,
    string? City,
    string? Address,
    string? Phone,
    bool PanBillEnabled = false,
    bool HasBranches = true,
    bool CbmsEnabled = false,
    string? CbmsSellerPan = null,
    string? CbmsUsername = null,
    string? CbmsPassword = null,
    bool AllowNegativeStock = false,
    bool KitchenDisplayEnabled = true,
    // null = leave unchanged (a save from a build without these fields must
    // not wipe them).
    decimal? ServiceChargePercent = null,
    bool? MinibarCheckRequired = null,
    bool WebsiteEnabled = true);

/// <summary>Whether a Settings PIN is configured for this company (the hash is never returned).</summary>
public record SettingsPinStatusDto(bool Configured);

public record VerifySettingsPinRequest(string Pin);

public record SetSettingsPinRequest(string? CurrentPin, string NewPin);

// ---- Branches (multi-branch, one business) ----

/// <summary>One location of the business. The primary branch is the one the
/// business was set up with: it cannot be deleted or deactivated, because
/// every pre-existing row in the database is stamped with it.</summary>
public record BranchDto(
    Guid Id, string Name, string? City, string? Address, string? Phone,
    bool IsPrimary, bool IsActive);

/// <summary>New branch. <paramref name="CopyCatalogue"/> (default true)
/// clones the primary branch's items, parties and chart of accounts into it,
/// so a second location is usable immediately instead of starting from an
/// empty book — the decision made on 11/29/2026.</summary>
public record CreateBranchRequest(
    string Name, string? City = null, string? Address = null, string? Phone = null,
    bool CopyCatalogue = true);

public record UpdateBranchRequest(
    string Name, string? City, string? Address, string? Phone, bool IsActive);