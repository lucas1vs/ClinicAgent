namespace ClinicAgent.Application.Abstractions.Services;

public interface IEmailService
{
    // Nome do provedor em uso (ex.: "Gmail" ou "Log"), para conferir a configuração.
    string ProviderName { get; }

    Task SendEmailVerificationCodeAsync(
        string email,
        string patientFirstName,
        string verificationCode,
        CancellationToken cancellationToken = default);

    // E-mail simples para testar se o envio está configurado.
    Task SendTestEmailAsync(string email, CancellationToken cancellationToken = default);
}

// O provedor de e-mail recusou ou não respondeu (vira 503 na API).
public sealed class EmailDeliveryException : Exception
{
    public EmailDeliveryException(string message, Exception? innerException = null)
        : base(message, innerException)
    {
    }
}
