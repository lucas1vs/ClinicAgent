using ClinicAgent.Domain.Entities;

namespace ClinicAgent.Application.Abstractions.Persistence;

public interface IProfessionalRepository
{
    Task<Professional?> GetByIdAsync(Guid professionalId);

    Task<Professional?> GetByIdWithWorkingHoursAsync(Guid professionalId);

    Task<IReadOnlyList<Professional>> ListByClinicAsync(Guid clinicId);

    Task AddAsync(Professional professional);

    Task SaveChangesAsync();
}
