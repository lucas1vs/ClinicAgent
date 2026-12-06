using ClinicAgent.Domain.Entities;

namespace ClinicAgent.Application.Abstractions.Persistence;

public interface IPatientContactAuthorizationRepository
{
    // Verdadeiro se o contato (número de WhatsApp) pode agir em nome do paciente.
    Task<bool> IsContactAuthorizedAsync(Guid patientId, Guid contactId);
}
