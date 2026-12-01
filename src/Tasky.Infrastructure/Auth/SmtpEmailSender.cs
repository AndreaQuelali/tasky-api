using MailKit.Net.Smtp;
using MailKit.Security;
using Microsoft.Extensions.Options;
using MimeKit;
using Tasky.Application.Auth;

namespace Tasky.Infrastructure.Auth;

public sealed class SmtpEmailSender(IOptions<EmailOptions> options) : IEmailSender
{
    private readonly EmailOptions _options = options.Value;

    public async Task SendPasswordResetAsync(string email, string resetUrl, CancellationToken ct)
    {
        var message = new MimeMessage();
        message.From.Add(MailboxAddress.Parse(_options.From));
        message.To.Add(MailboxAddress.Parse(email));
        message.Subject = "Restablece tu contraseña de TASKY";

        var safeUrl = System.Net.WebUtility.HtmlEncode(resetUrl);
        message.Body = new BodyBuilder
        {
            TextBody = $"Para crear una nueva contraseña abre este enlace (válido durante 1 hora):\n\n{resetUrl}\n\nSi no lo solicitaste, ignora este correo.",
            HtmlBody = $"<p>Para crear una nueva contraseña abre este enlace (válido durante 1 hora):</p><p><a href=\"{safeUrl}\">Restablecer contraseña</a></p><p>Si no lo solicitaste, ignora este correo.</p>",
        }.ToMessageBody();

        using var client = new SmtpClient();
        await client.ConnectAsync(_options.Host, _options.Port, SecureSocketOptions.Auto, ct);
        await client.SendAsync(message, ct);
        await client.DisconnectAsync(true, ct);
    }
}
