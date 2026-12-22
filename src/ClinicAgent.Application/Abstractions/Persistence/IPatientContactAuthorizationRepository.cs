using ClinicAgent.Domain.Entities;

namespace ClinicAgent.Application.Abstractions.Persistence;

public interface IPatientContactAuthorizationRepository
{
    // Verdadeiro se o contato (número de WhatsApp) pode agir em nome do paciente.
    Task<bool> IsContactAuthorizedAsync(Guid patientId, Guid contactId);

    // Pacientes pelos quais o contato pode agir (ele mesmo e dependentes).
    Task<IReadOnlyList<Patient>> ListAuthorizedPatientsAsync(Guid contactId);

    // Vínculos autorizados do contato, com o paciente. RequestedByContactId vazio = o telefone é do próprio paciente.
    Task<IReadOnlyList<PatientContactAuthorization>> ListAuthorizationsAsync(Guid contactId);

    // O telefone próprio do responsável está autorizado para o dependente?
    Task<bool> SharesOwnContactAsync(Guid guardianPatientId, Guid dependentPatientId);

    Task AddAsync(PatientContactAuthorization authorization);
}
