using ClinicAgent.Domain.Entities;

namespace ClinicAgent.Application.Abstractions.Persistence;

public interface IPatientContactAuthorizationRepository
{
    // Verdadeiro se o contato (número de WhatsApp) pode agir em nome do paciente.
    Task<bool> IsContactAuthorizedAsync(Guid patientId, Guid contactId);

    // Pacientes pelos quais o contato pode agir (ele mesmo e dependentes).
    Task<IReadOnlyList<Patient>> ListAuthorizedPatientsAsync(Guid contactId);

    Task AddAsync(PatientContactAuthorization authorization);
}
