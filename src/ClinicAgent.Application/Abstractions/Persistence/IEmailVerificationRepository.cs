using ClinicAgent.Domain.Entities;

namespace ClinicAgent.Application.Abstractions.Persistence;

public interface IEmailVerificationRepository
{
    Task<EmailVerification?> GetByIdAsync(Guid emailVerificationId);

    Task AddAsync(EmailVerification verification);

    Task SaveChangesAsync();
}
