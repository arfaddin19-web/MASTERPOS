using MasterPOS.Domain.Common;

namespace MasterPOS.Domain.Core;

/// <summary>
/// One row per local install today (the First-Time Setup wizard's output),
/// one row per tenant once Cloud mode ships — the migration between the two
/// is a data move, not a schema change (roadmap §4.3).
/// </summary>
public class Company : AuditableEntity
{
    public string Name { get; set; } = null!;

    /// <summary>
    /// ORG CODE — the tenant's slug on the login form (roadmap §4.5 / D2),
    /// e.g. <c>acme-cafe</c>. This is how "which company?" gets answered for
    /// a mobile app or any client that has no subdomain to derive it from.
    ///
    /// NULL on every OnPrem install: the org field is hidden in that mode and
    /// local boxes are single-company, so a slug would be dead data. Cloud
    /// onboarding sets it (lowercase by convention; SQL Server's default
    /// CI collation backs the comparison in AuthService regardless).
    /// Unique (filtered) so two tenants can never share a code — the lookup
    /// that follows must resolve to exactly one company or refuse.</summary>
    public string? Slug { get; set; }

    /// <summary>The legal / registered trading name shown on receipts &amp;
    /// invoices, if different from <see cref="Name"/>.</summary>
    public string? RegisteredName { get; set; }

    public string? PanNumber { get; set; }
    public BusinessType BusinessType { get; set; }

    /// <summary>Master switch (set during Initial Setup) that turns the whole
    /// Payroll &amp; Workforce module on or off across the app.</summary>
    public bool PayrollEnabled { get; set; } = true;

    /// <summary>Master switch for the TDS (Tax Deducted at Source) module —
    /// e.g. the TDS Register report is hidden when this is off.</summary>
    public bool TdsEnabled { get; set; } = true;

    /// <summary>Stored so a provider can switch billing on/off for a business;
    /// today the core sale flow always bills. Used by POS/Order screens.</summary>
    public bool BillingEnabled { get; set; } = true;

    /// <summary>Whether printing physical bills/receipts is on. When off, the
    /// POS hides the invoice print actions.</summary>
    public bool BillPrintingEnabled { get; set; } = true;

    /// <summary>Master switch for the Kitchen Display module (edited in
    /// Settings -&gt; Modules). When off the Kitchen Display page disappears from
    /// the nav and is blocked on direct URL; the KOT print flow is unaffected.</summary>
    public bool KitchenDisplayEnabled { get; set; } = true;

    /// <summary>Hotel billing: % service charge posted onto a guest folio at
    /// settle time (0 = off). Edited in Settings → Business Profile (hotel
    /// builds) — see HotelFolioService.SettleAsync.</summary>
    public decimal ServiceChargePercent { get; set; } = 0m;

    /// <summary>Hotel billing: settling a folio must confirm the minibar was
    /// checked (the settle request carries the confirmation).</summary>
    public bool MinibarCheckRequired { get; set; }

    public TaxRegistrationType TaxRegistrationType { get; set; }
    public string? VatRegistrationNumber { get; set; }
    public decimal VatRatePercent { get; set; } = 13.00m;

    /// <summary>Only meaningful when <see cref="TaxRegistrationType"/> is VAT.
    /// When true operators may also issue PAN (abbreviated) sales invoices
    /// alongside VAT bills; when false only VAT bills are available. Always
    /// forced false for PAN-registered businesses (only PAN bills issued).</summary>
    public bool PanBillEnabled { get; set; } = false;

    /// <summary>Master switch for the CFBMS — IRD e-billing — real-time sync.
    /// When on, every closed VAT/PAN sale bill and posted credit note is
    /// pushed to the Government Revenue Information System's e-Billing API
    /// (cbapi.ird.gov.np) with the credentials below. When off (default) the
    /// columns below are ignored and bills close locally only.</summary>
    public bool CbmsEnabled { get; set; }

    /// <summary>The seller's PAN sent as <c>seller_pan</c> in every CBMS
    /// payload. Normally the same as <see cref="PanNumber"/>; kept separate
    /// so the e-billing account can be configured without touching the
    /// tax-registration PAN.</summary>
    public string? CbmsSellerPan { get; set; }

    /// <summary>CBMS taxpayer-login credentials — the e-billing portal's
    /// username/password, sent Plain in every payload body (the IRD API
    /// authenticates per-request this way, no token handshake).</summary>
    public string? CbmsUsername { get; set; }
    public string? CbmsPassword { get; set; }

    /// <summary>Whether the business operates separate branches. When false
    /// the primary-branch settings (name, city, address, phone) are not
    /// applicable and are hidden from the operator — only a single-location
    /// company exists. Defaults to true for existing installs.</summary>
    public bool HasBranches { get; set; } = true;

    /// <summary>Shows the <c>Website</c> heading in the nav — the Modules
    /// toggle (Settings → Modules) for the web-ordering admin panel. Defaults
    /// to true so existing installs keep their heading until the operator
    /// switches it off.</summary>
    public bool WebsiteEnabled { get; set; } = true;

    public string PrimaryCurrencyCode { get; set; } = "NPR";

    /// <summary>When true the product-item-code is auto-generated on create
    /// as {GroupCode}.{Serial} (e.g. 1.1, 1.2). When false the user must
    /// supply a unique code manually.</summary>
    public bool AutoGenerateItemCode { get; set; } = true;

    /// <summary>Stock policy at billing. When true (current default) a bill may
    /// close even if a line — or, for a Recipe line, one of its BOM components —
    /// would take that item's on-hand balance below zero. When false, closing a
    /// bill is refused if any stocked product (or any Recipe's ingredient) needs
    /// more than what's in stock.</summary>
    public bool AllowNegativeStock { get; set; }

    public ICollection<Branch> Branches { get; set; } = new List<Branch>();
}
