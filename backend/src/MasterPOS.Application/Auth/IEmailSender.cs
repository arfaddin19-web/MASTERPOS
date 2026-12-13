namespace MasterPOS.Application.Auth;

/// <summary>
/// Delivers a password-reset code. Extracted from
/// <see cref="PasswordResetService"/> for two reasons:
///
/// <para>1. <b>Testability.</b> The service withdraws a code the moment
/// delivery fails (a code nobody received must not stay usable), so with the
/// SMTP client inlined no test could ever obtain a valid code and exercise the
/// verify path at all.</para>
///
/// <para>2. <b>Honest configuration state.</b> <see cref="IsConfigured"/> is
/// what the service checks BEFORE looking up any account, so "not configured"
/// is answered identically for every username instead of becoming an oracle.
/// </para>
/// </summary>
public interface IEmailSender
{
    /// <summary>False until the operator has filled in a usable transport.
    /// Deliberately requires every field the send actually needs, so a
    /// half-filled section reads as OFF rather than failing per-message.</summary>
    bool IsConfigured { get; }

    Task SendAsync(string to, string subject, string body, CancellationToken ct = default);
}
