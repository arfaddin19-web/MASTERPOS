namespace MasterPOS.Application.Setup;

/// <summary>
/// The Initial Setup wizard's single submit — Business Type, the module
/// toggles (Payroll, TDS, Billing, Bill Printing), tax/company details,
/// default payment modes and the initial Admin login it provisions. One
/// local install = exactly one Company, so this runs exactly once. Receipt
/// / KOT paper layout is NOT captured here — it defaults to the built-in
/// print formats and is configured later under Utilities → Print Format.
/// </summary>
/// <param name="BusinessType">Enum member name: "Cafe", "Trading" or "Hotel".</param>
/// <param name="TaxRegistrationType">Enum member name: "Vat" or "Pan".</param>
/// <param name="Slug">Org code for Cloud-mode login. Optional: when omitted
/// (every existing caller, and the SPA's wizard) one is derived from
/// <paramref name="CompanyName"/>, so a fresh Cloud database can never produce
/// a company that cannot log in. OnPrem never reads it.</param>
public record SetupCompanyRequest(
    string CompanyName,
    string? RegisteredName,
    string BusinessType,
    string? PanNumber,
    string TaxRegistrationType,
    string? VatRegistrationNumber,
    decimal VatRatePercent,
    bool PayrollEnabled,
    bool TdsEnabled,
    bool BillingEnabled,
    bool BillPrintingEnabled,
    string BranchName,
    string? City,
    string? Address,
    string? Phone,
    IReadOnlyList<SetupPaymentModeRequest>? PaymentModes,
    IReadOnlyList<SetupPrinterRequest>? Printers,
    string AdminFullName,
    string AdminUsername,
    string AdminPassword,
    string? AdminEmail,
    bool PanBillEnabled = false,
    string? Slug = null);

/// <summary>
/// Cloud onboarding — the admin-only, repeatable counterpart to the
/// first-time wizard (SAAS-ROADMAP Phase 1 "Onboarding flow"). Setup runs
/// exactly once per install; this provisions ADDITIONAL tenants on a shared
/// Cloud host, which is why it carries the org code and setup does not.
///
/// Only the fields a vendor actually knows at provisioning time are required;
/// everything else falls back to the wizard's own defaults (BusinessType is
/// the one deliberate exception — it gates the Dining/Payroll features, so a
/// silent "Cafe" default would be wrong for a retail tenant and is therefore
/// mandatory). Module toggles start at the wizard defaults (all on) and are
/// edited afterwards under Settings → Modules; VAT/PAN details under Settings
/// → Business Profile.
/// </summary>
/// <param name="Slug">Org code this tenant logs in with. Required: it IS the
/// login key, so it is chosen deliberately rather than derived. Normalised to
/// lowercase; rejected if already taken.</param>
/// <param name="BusinessType">Enum member name: "Cafe", "Trading" or "Hotel".</param>
public record OnboardCompanyRequest(
    string CompanyName,
    string Slug,
    string BusinessType,
    string AdminFullName,
    string AdminUsername,
    string AdminPassword,
    string? AdminEmail = null,
    string? BranchName = null,
    string TaxRegistrationType = "Vat",
    decimal VatRatePercent = 13);

/// <summary>One default payment-mode row created during setup. Code is the
/// PaymentMode enum name — Cash, Card, eSewa, Khalti, BankTransfer.</summary>
public record SetupPaymentModeRequest(string Code, bool IsEnabled);

/// <summary>One printer row created during setup. PrinterType is the
/// PrinterType enum name ("Receipt" or "Kot"); Station is a KotStation enum
/// name ("Kitchen" or "Bar") and meaningful only for KOT printers.</summary>
public record SetupPrinterRequest(
    string Name,
    string PrinterType,
    string? Station,
    string? ConnectionInfo,
    bool IsEnabled);

public record SetupStatusResponse(bool IsSetupComplete);

/// <summary>
/// The organisation THIS install belongs to, read by
/// <c>/api/app-info/version</c> so the login screen can draw the SAME
/// two-field form on a local install as it does on a branded cloud address
/// (docs/PARITY-PLAN.md D4). OnPrem still resolves login from the username
/// alone — this only feeds the "Signing in to …" line.
///
/// Reported ONLY when the database holds exactly one company. OnPrem is
/// single-company by construction, so more than one means the rule is
/// already broken and putting any slug in front of a user would be a guess
/// (and on a shared host, a guess that points at a tenant). Null then, and
/// the line falls back to the generic wording — identical shape, no value.
///
/// <paramref name="Slug"/> is nullable because an install set up before
/// 11/21/2026 has <c>Companies.Slug = NULL</c> (the wizard only started
/// deriving codes then). The NAME is still reported for those: the line can
/// say whose workspace this is even where there is no code to show.
/// </summary>
public record LocalOrgInfo(string? Slug, string Name);

/// <summary>Ids of the rows just created, plus the org code the new company
/// logs in with in Cloud mode (derived when the caller did not supply one) —
/// the provisioning caller needs it to hand to the tenant's staff.</summary>
public record SetupCompanyResponse(Guid CompanyId, Guid BranchId, Guid AdminUserId, Guid AdminRoleId, string Slug);