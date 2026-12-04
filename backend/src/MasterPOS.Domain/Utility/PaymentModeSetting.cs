using MasterPOS.Domain.Masters;

namespace MasterPOS.Domain.Utility;

/// <summary>
/// Maps to table Utility.PaymentModes — named PaymentModeSetting in C# so
/// it can't be confused with the Common.PaymentMode enum (the value used
/// on an actual OrderPayment/PartyPayment). This table is just which modes
/// a company has switched on, matching Settings → Payment Modes.
/// </summary>
public class PaymentModeSetting
{
    public Guid Id { get; set; }
    public Guid CompanyId { get; set; }

    /// <summary>The enum name as text — Cash, Card, eSewa, Khalti,
    /// BankTransfer. Kept as a plain string here (not the enum) because
    /// this row's whole purpose is enabling/disabling one, independent of
    /// any single transaction.</summary>
    public string Code { get; set; } = null!;
    public bool IsEnabled { get; set; } = true;

    /// <summary>True when the row was added by the admin from the settings
    /// page rather than auto-seeded from the enum. Only these rows may be
    /// deleted — a seeded mode (Cash, Card, Fonepay, …) always comes back.</summary>
    public bool IsCustom { get; set; }

    /// <summary>Fonepay dynamic-QR settlement. When true the register can
    /// render a Fonepay QR code at the till; the credential fields below are
    /// what the operator supplies from their Fonepay merchant onboarding.</summary>
    public bool IsDynamicQrEnabled { get; set; }

    public string? QrMerchantId { get; set; }
    public string? QrMerchantName { get; set; }
    public string? QrUsername { get; set; }
    public string? QrPassword { get; set; }

    /// <summary>The Fonepay merchant secret key — used with the merchant id
    /// to HMAC-SHA512-sign each dynamic-QR request. Never returned to the
    /// settings page once saved (API echoes it back masked).</summary>
    public string? QrSecretKey { get; set; }

    /// <summary>Fonepay environment the credentials belong to —
    /// "Sandbox" or "Production".</summary>
    public string? QrEnvironment { get; set; }

    /// <summary>Where Fonepay redirects the payer back after a QR payment
    /// (a webhook/return URL for the till).</summary>
    public string? QrReturnUrl { get; set; }

    /// <summary>The ChartOfAccount this mode's money lands in (or leaves
    /// from) on a posted journal. Null means "no override" — the posting
    /// service falls back to its own heuristic (Cash → Cash account,
    /// everything else → Bank, …). Only non-group accounts may be set.</summary>
    public Guid? ChartOfAccountId { get; set; }
    public ChartOfAccount? ChartOfAccount { get; set; }
}
