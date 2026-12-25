using System.Net;
using System.Net.Mail;
using Microsoft.Extensions.Options;

namespace Noetrum.Modules.Notifications.Application;

public sealed record OutgoingEmail(string To, string Subject, string Body);

/// <summary>Thrown when an email can't be sent. <see cref="IsPermanent"/> means retrying won't help.</summary>
public sealed class EmailSendException(string message, bool isPermanent, Exception? inner = null) : Exception(message, inner)
{
    public bool IsPermanent { get; } = isPermanent;
}

public interface IEmailSender
{
    /// <exception cref="EmailSendException">The server refused the message or couldn't be reached.</exception>
    Task SendAsync(OutgoingEmail email, CancellationToken cancellationToken);
}

/// <summary>Sends through an SMTP relay with STARTTLS. Messages are plain text and marked as automatic replies.</summary>
internal sealed class SmtpEmailSender(IOptionsMonitor<NotificationsOptions> options) : IEmailSender
{
    public async Task SendAsync(OutgoingEmail email, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(email);
        var settings = options.CurrentValue.Email;
        using var message = new MailMessage(settings.From!, email.To, email.Subject, email.Body) { IsBodyHtml = false };

        // RFC 3834: tells mail systems (and our own email-to-ticket, later) not to auto-reply to notifications.
        message.Headers.Add("Auto-Submitted", "auto-generated");
        message.Headers.Add("X-Auto-Response-Suppress", "All");

        // SmtpClient isn't thread-safe and holds one connection, so each send gets its own.
        using var client = new SmtpClient(settings.Smtp.Host, settings.Smtp.Port)
        {
            EnableSsl = settings.Smtp.Security == SmtpSecurity.StartTls,
            DeliveryMethod = SmtpDeliveryMethod.Network,
            Timeout = (int)settings.Smtp.Timeout.TotalMilliseconds,
        };
        if (!string.IsNullOrEmpty(settings.Smtp.Username))
        {
            client.Credentials = new NetworkCredential(settings.Smtp.Username, settings.Smtp.Password);
        }

        try
        {
            await client.SendMailAsync(message, cancellationToken);
        }
        catch (SmtpFailedRecipientException ex)
        {
            throw new EmailSendException($"The server refused the recipient ({(int)ex.StatusCode}).", IsPermanent(ex.StatusCode), ex);
        }
        catch (SmtpException ex)
        {
            throw new EmailSendException($"SMTP error {(int)ex.StatusCode}: {ex.Message}", IsPermanent(ex.StatusCode), ex);
        }
        catch (FormatException ex)
        {
            throw new EmailSendException("The address isn't valid.", isPermanent: true, ex);
        }
    }

    // 5xx replies are permanent, except "mailbox busy/unavailable" style ones that clear up.
    private static bool IsPermanent(SmtpStatusCode code) =>
        (int)code >= 500 && code is not (SmtpStatusCode.MailboxBusy or SmtpStatusCode.MailboxUnavailable or SmtpStatusCode.ServiceNotAvailable);
}
