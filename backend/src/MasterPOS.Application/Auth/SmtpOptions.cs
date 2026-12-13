namespace MasterPOS.Application.Auth;

/// <summary>
/// SMTP delivery for password-reset codes. Loaded ONCE at boot from the
/// <c>Auth:Smtp</c> section (mirrors how <c>WebOrderOptions</c> is loaded) and
/// registered as a singleton, because the credentials are configuration and
/// never change per request.
///
/// LEFT EMPTY IN THE SHIPPED TEMPLATE ON PURPOSE: there is no mailer anywhere
/// in this product today and no default a client could accidentally send from.
/// Until an operator fills this in, the forgot-password endpoint answers with
/// one uniform "not configured" error for EVERY username (checked before the
/// account is even looked up, so it cannot become a username oracle) and points
/// at the administrator reset instead.
/// </summary>
public sealed class SmtpOptions
{
    public string Host { get; set; } = string.Empty;

    /// <summary>Gmail's submission port; 465 needs SslMode=SmtpOnConnect and is
    /// deliberately not supported here.</summary>
    public int Port { get; set; } = 587;

    /// <summary>SMTP username. For Gmail this is the full address; the account
    /// PASSWORD will not work -- Google requires a 16-character App Password
    /// (Google Account -> Security -> 2-Step Verification -> App passwords).</summary>
    public string Username { get; set; } = string.Empty;

    public string Password { get; set; } = string.Empty;

    /// <summary>Envelope sender. Must be an address the SMTP account is allowed
    /// to send as, or Gmail rejects the send.</summary>
    public string From { get; set; } = string.Empty;

    public string FromName { get; set; } = "MasterPOS";

    public bool EnableSsl { get; set; } = true;

    /// <summary>Requires BOTH Host and From: a half-filled section must never
    /// send from an empty envelope, so "partly configured" reads as OFF.</summary>
    public bool IsConfigured =>
        !string.IsNullOrWhiteSpace(Host) && !string.IsNullOrWhiteSpace(From);
}
