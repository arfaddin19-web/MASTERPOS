using System.Net;
using System.Net.Mail;

namespace MasterPOS.Application.Auth;

/// <summary>
/// Sends through <c>System.Net.Mail.SmtpClient</c> -- part of the shared
/// framework, so shipping a mailer adds NO package and no native dependency to
/// an installer that has never had one.
///
/// <para><c>Auth:Smtp</c> ships empty (see <see cref="SmtpOptions"/>), so
/// <see cref="IsConfigured"/> is false until an operator fills it in; the
/// service then refuses before touching any account.</para>
/// </summary>
public sealed class SmtpEmailSender : IEmailSender
{
    private readonly SmtpOptions _options;

    public SmtpEmailSender(SmtpOptions options) => _options = options;

    public bool IsConfigured => _options.IsConfigured;

    public async Task SendAsync(string to, string subject, string body, CancellationToken ct = default)
    {
        if (!IsConfigured)
            throw new InvalidOperationException("SMTP is not configured.");

        var mail = new MailMessage
        {
            From = new MailAddress(_options.From, _options.FromName),
            Subject = subject,
            IsBodyHtml = false,
            Body = body,
        };
        mail.To.Add(to);

        using var client = new SmtpClient(_options.Host, _options.Port)
        {
            EnableSsl = _options.EnableSsl,
            // Gmail accepts the connection unauthenticated but refuses the SEND
            // without credentials, so only omit Username for a trusted relay.
            Credentials = string.IsNullOrWhiteSpace(_options.Username)
                ? null
                : new NetworkCredential(_options.Username, _options.Password),
            DeliveryMethod = SmtpDeliveryMethod.Network,
        };

        await client.SendMailAsync(mail);
    }
}
