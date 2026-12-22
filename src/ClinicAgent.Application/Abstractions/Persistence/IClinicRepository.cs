using ClinicAgent.Domain.Entities;

namespace ClinicAgent.Application.Abstractions.Persistence;

public interface IClinicRepository
{
    Task<Clinic?> GetByIdAsync(Guid clinicId);

    Task<Clinic?> GetByPhoneNumberAsync(string phoneNumber);

    Task AddAsync(Clinic clinic);

    Task SaveChangesAsync();
}
