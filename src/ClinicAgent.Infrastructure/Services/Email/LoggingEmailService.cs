using ClinicAgent.Application.Abstractions.Services;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace ClinicAgent.Infrastructure.Services.Email;

// Usado quando o Gmail não está configurado. Em desenvolvimento mostra o código no log
// para permitir testar o fluxo; fora dele nunca grava o código.
public sealed class LoggingEmailService : IEmailService
{
    private readonly ILogger<LoggingEmailService> _logger;
    private readonly IHostEnvironment _environment;

    public LoggingEmailService(ILogger<LoggingEmailService> logger, IHostEnvironment environment)
    {
        _logger = logger;
        _environment = environment;
    }

    public string ProviderName => "Log (e-mail não configurado)";

    public Task SendTestEmailAsync(string email, CancellationToken cancellationToken = default)
    {
        _logger.LogWarning(
            "E-mail não configurado: o teste para {Email} não foi enviado. Defina Email:GmailAddress e Email:GmailAppPassword.",
            email);

        return Task.CompletedTask;
    }

    public Task SendEmailVerificationCodeAsync(
        string email,
        string patientFirstName,
        string verificationCode,
        CancellationToken cancellationToken = default)
    {
        if (_environment.IsDevelopment())
        {
            _logger.LogWarning(
                "E-mail não configurado. Código de verificação (somente desenvolvimento): {Code}",
                verificationCode);
        }
        else
        {
            _logger.LogError("E-mail não configurado: o código de verificação não foi enviado.");
        }

        return Task.CompletedTask;
    }
}
