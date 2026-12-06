using ClinicAgent.Application.Abstractions.Services;
using MailKit.Net.Smtp;
using MailKit.Security;
using MimeKit;

namespace ClinicAgent.Infrastructure.Services.Email;

// Envio pelo SMTP do Gmail com senha de app (mesma abordagem do CentralIT).
public sealed class GmailEmailService : IEmailService
{
    private const string SmtpHost = "smtp.gmail.com";
    private const int SmtpPort = 587;

    private readonly string _senderEmail;
    private readonly string _appPassword;
    private readonly string _senderName;

    public GmailEmailService(string senderEmail, string appPassword, string senderName)
    {
        if (string.IsNullOrWhiteSpace(senderEmail))
            throw new ArgumentException("O e-mail remetente não foi informado.", nameof(senderEmail));

        if (string.IsNullOrWhiteSpace(appPassword))
            throw new ArgumentException("A senha de aplicativo não foi informada.", nameof(appPassword));

        _senderEmail = senderEmail.Trim();
        _appPassword = appPassword.Replace(" ", string.Empty).Trim();
        _senderName = string.IsNullOrWhiteSpace(senderName) ? "ClinicAgent" : senderName.Trim();
    }

    public async Task SendEmailVerificationCodeAsync(
        string email,
        string patientFirstName,
        string verificationCode,
        CancellationToken cancellationToken = default)
    {
        var message = new MimeMessage();

        message.From.Add(new MailboxAddress(_senderName, _senderEmail));
        message.To.Add(MailboxAddress.Parse(email));
        message.Subject = $"Código de verificação - {_senderName}";

        var name = System.Net.WebUtility.HtmlEncode(patientFirstName);

        message.Body = new BodyBuilder
        {
            TextBody = $"""
                Olá, {patientFirstName}!

                Seu código para confirmar o cadastro em {_senderName} é: {verificationCode}

                O código expira em 5 minutos.

                Se você não pediu este cadastro, ignore este e-mail.
                """,
            HtmlBody = $"""
                <p>Olá, {name}!</p>
                <p>Seu código para confirmar o cadastro em {System.Net.WebUtility.HtmlEncode(_senderName)} é:</p>
                <h1>{verificationCode}</h1>
                <p>O código expira em <strong>5 minutos</strong>.</p>
                <p>Se você não pediu este cadastro, ignore este e-mail.</p>
                """
        }.ToMessageBody();

        using var smtpClient = new SmtpClient();

        await smtpClient.ConnectAsync(SmtpHost, SmtpPort, SecureSocketOptions.StartTls, cancellationToken);
        await smtpClient.AuthenticateAsync(_senderEmail, _appPassword, cancellationToken);
        await smtpClient.SendAsync(new MailKit.SendRequest(message), cancellationToken);
        await smtpClient.DisconnectAsync(true, cancellationToken);
    }
}
