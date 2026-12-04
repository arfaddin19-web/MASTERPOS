namespace MasterPOS.Domain.Core;

/// <summary>
/// The company-wide security PIN that guards the Settings page. One row per
/// company (a single hashed value — never stored in plain text, never echoed
/// back to the client). Anyone may open Settings only after proving the PIN;
/// only the current PIN holder can replace it. It exists so the owner keeps
/// control of sensitive configuration while staff can still be logged in.
/// </summary>
public class SettingsPin
{
    public Guid Id { get; set; }
    public Guid CompanyId { get; set; }
    public Company Company { get; set; } = null!;

    /// <summary>Hash of the numeric PIN (a PasswordHasher string, not reversible).</summary>
    public string PinHash { get; set; } = null!;

    public DateTime UpdatedAtUtc { get; set; }
    public Guid? UpdatedByUserId { get; set; }
}