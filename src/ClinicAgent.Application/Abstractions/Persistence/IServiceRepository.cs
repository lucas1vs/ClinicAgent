using ClinicAgent.Domain.Entities;

namespace ClinicAgent.Application.Abstractions.Persistence;

public interface IServiceRepository
{
    Task<Service?> GetByIdAsync(Guid serviceId);

    Task<IReadOnlyList<Service>> ListByClinicAsync(Guid clinicId, bool onlyActive);

    Task AddAsync(Service service);

    Task SaveChangesAsync();
}
