using MailKit.Net.Smtp;
using MailKit.Security;
using MimeKit;

namespace ClinicAgent.Infrastructure.Services.Email;

// Separa o envio SMTP da montagem da mensagem, para testar sem falar com o Gmail.
public interface ISmtpTransport
{
    Task SendAsync(MimeMessage message, CancellationToken cancellationToken);
}

public sealed class GmailSmtpTransport : ISmtpTransport
{
    private const string SmtpHost = "smtp.gmail.com";
    private const int SmtpPort = 587;

    private readonly string _username;
    private readonly string _appPassword;

    public GmailSmtpTransport(string username, string appPassword)
    {
        _username = username;
        _appPassword = appPassword;
    }

    public async Task SendAsync(MimeMessage message, CancellationToken cancellationToken)
    {
        using var smtpClient = new SmtpClient { Timeout = 20_000 };

        await smtpClient.ConnectAsync(SmtpHost, SmtpPort, SecureSocketOptions.StartTls, cancellationToken);
        await smtpClient.AuthenticateAsync(_username, _appPassword, cancellationToken);
        await smtpClient.SendAsync(new MailKit.SendRequest(message), cancellationToken);
        await smtpClient.DisconnectAsync(true, cancellationToken);
    }
}
