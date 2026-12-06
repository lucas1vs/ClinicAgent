using System.Net;
using ClinicAgent.Application.Abstractions.Services;
using MailKit;
using MailKit.Security;
using MimeKit;

namespace ClinicAgent.Infrastructure.Services.Email;

// Envio pelo SMTP do Gmail com senha de app (mesma abordagem do CentralIT).
public sealed class GmailEmailService : IEmailService
{
    private readonly string _senderEmail;
    private readonly string _senderName;
    private readonly ISmtpTransport _transport;

    public GmailEmailService(string senderEmail, string appPassword, string senderName)
        : this(senderEmail, senderName, new GmailSmtpTransport(
            senderEmail?.Trim() ?? string.Empty,
            NormalizePassword(appPassword)))
    {
    }

    public GmailEmailService(string senderEmail, string senderName, ISmtpTransport transport)
    {
        if (string.IsNullOrWhiteSpace(senderEmail))
            throw new ArgumentException("O e-mail remetente não foi informado.", nameof(senderEmail));

        _senderEmail = senderEmail.Trim();
        _senderName = string.IsNullOrWhiteSpace(senderName) ? "ClinicAgent" : senderName.Trim();
        _transport = transport;
    }

    public string ProviderName => "Gmail";

    public Task SendEmailVerificationCodeAsync(
        string email,
        string patientFirstName,
        string verificationCode,
        CancellationToken cancellationToken = default) =>
        SendAsync(BuildVerificationMessage(email, patientFirstName, verificationCode), cancellationToken);

    public Task SendTestEmailAsync(string email, CancellationToken cancellationToken = default) =>
        SendAsync(BuildTestMessage(email), cancellationToken);

    public MimeMessage BuildVerificationMessage(string email, string patientFirstName, string verificationCode)
    {
        var name = WebUtility.HtmlEncode(patientFirstName);
        var clinic = WebUtility.HtmlEncode(_senderName);

        return CreateMessage(email, $"Código de verificação - {_senderName}", new BodyBuilder
        {
            TextBody = $"""
                Olá, {patientFirstName}!

                Seu código para confirmar o cadastro em {_senderName} é: {verificationCode}

                O código expira em 5 minutos.

                Se você não pediu este cadastro, ignore este e-mail.
                """,
            HtmlBody = $"""
                <p>Olá, {name}!</p>
                <p>Seu código para confirmar o cadastro em {clinic} é:</p>
                <h1>{verificationCode}</h1>
                <p>O código expira em <strong>5 minutos</strong>.</p>
                <p>Se você não pediu este cadastro, ignore este e-mail.</p>
                """
        });
    }

    public MimeMessage BuildTestMessage(string email) =>
        CreateMessage(email, $"Teste de envio - {_senderName}", new BodyBuilder
        {
            TextBody = "Se você recebeu este e-mail, o envio do ClinicAgent está configurado corretamente.",
            HtmlBody = "<p>Se você recebeu este e-mail, o envio do <strong>ClinicAgent</strong> está configurado corretamente.</p>"
        });

    private MimeMessage CreateMessage(string email, string subject, BodyBuilder body)
    {
        if (!MailboxAddress.TryParse(email, out var to) || string.IsNullOrWhiteSpace(to.Address) || !to.Address.Contains('@'))
            throw new ArgumentException("E-mail de destino inválido.", nameof(email));

        var message = new MimeMessage();
        message.From.Add(new MailboxAddress(_senderName, _senderEmail));
        message.To.Add(to);
        message.Subject = subject;
        message.Body = body.ToMessageBody();
        return message;
    }

    private async Task SendAsync(MimeMessage message, CancellationToken cancellationToken)
    {
        try
        {
            await _transport.SendAsync(message, cancellationToken);
        }
        catch (AuthenticationException exception)
        {
            throw new EmailDeliveryException(
                "O Gmail recusou o login. Confira o e-mail remetente e a senha de app.", exception);
        }
        catch (Exception exception) when (exception is ServiceNotConnectedException
                                              or ProtocolException
                                              or CommandException
                                              or IOException
                                              or System.Net.Sockets.SocketException
                                              or TimeoutException)
        {
            throw new EmailDeliveryException("Não foi possível enviar o e-mail pelo Gmail.", exception);
        }
    }

    private static string NormalizePassword(string appPassword)
    {
        if (string.IsNullOrWhiteSpace(appPassword))
            throw new ArgumentException("A senha de aplicativo não foi informada.", nameof(appPassword));

        return appPassword.Replace(" ", string.Empty).Trim();
    }
}
