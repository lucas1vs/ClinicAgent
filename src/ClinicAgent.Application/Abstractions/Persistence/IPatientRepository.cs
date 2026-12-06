using ClinicAgent.Domain.Entities;

namespace ClinicAgent.Application.Abstractions.Persistence;

public interface IPatientRepository
{
    Task<Patient?> GetByIdAsync(Guid patientId);

    Task<Patient?> GetByCpfHmacAsync(string cpfHmac);

    Task AddAsync(Patient patient);

    Task SaveChangesAsync();
}
