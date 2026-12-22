using ClinicAgent.Domain.Entities;

namespace ClinicAgent.Application.Abstractions.Persistence;

public interface IPatientRepository
{
    Task<Patient?> GetByIdAsync(Guid patientId);

    // O CPF é único dentro de cada clínica.
    Task<Patient?> GetByCpfHmacAsync(Guid clinicId, string cpfHmac);

    Task AddAsync(Patient patient);

    Task SaveChangesAsync();
}
