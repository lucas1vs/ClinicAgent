namespace ClinicAgent.Application.Abstractions.Services;

public interface IEmailService
{
    Task SendEmailVerificationCodeAsync(
        string email,
        string patientFirstName,
        string verificationCode,
        CancellationToken cancellationToken = default);
}
