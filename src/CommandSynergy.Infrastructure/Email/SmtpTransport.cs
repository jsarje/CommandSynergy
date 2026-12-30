using System.Net;
using System.Net.Mail;
using System.Text;
using CommandSynergy.Application.Abstractions;

namespace CommandSynergy.Infrastructure.Email;

internal sealed class SmtpTransport : ISmtpTransport
{
    public async Task SendAsync(
        SmtpOptions options,
        SmtpEmailMessage message,
        CancellationToken cancellationToken = default)
    {
        using var client = new SmtpClient(options.Host, options.Port)
        {
            DeliveryMethod = SmtpDeliveryMethod.Network,
            EnableSsl = options.EnableSsl,
            UseDefaultCredentials = false,
        };
        if (!string.IsNullOrWhiteSpace(options.UserName))
        {
            client.Credentials = new NetworkCredential(options.UserName, options.Password);
        }

        using var mailMessage = new MailMessage(message.FromAddress, message.Recipient)
        {
            Subject = message.Subject,
            SubjectEncoding = Encoding.UTF8,
            Body = message.Body,
            BodyEncoding = Encoding.UTF8,
            IsBodyHtml = false,
        };

        try
        {
            await client.SendMailAsync(mailMessage, cancellationToken).ConfigureAwait(false);
        }
        catch (Exception exception) when (
            exception is SmtpException
            or IOException
            or System.Security.Authentication.AuthenticationException
            or System.Net.Sockets.SocketException)
        {
            throw new EmailDeliveryException(exception);
        }
    }
}
