using ClinicAgent.Domain.Entities;

namespace ClinicAgent.Application.Abstractions.Persistence;

public interface IPrivacyRepository
{
    Task<PrivacyNotice?> GetCurrentNoticeAsync(Guid clinicId);

    // Todas as versões, da mais nova para a mais antiga.
    Task<IReadOnlyList<PrivacyNotice>> ListNoticesAsync(Guid clinicId);

    // Substitui a versão vigente e grava a nova numa transação. Lança InvalidOperationException se outra
    // publicação passou na frente.
    Task PublishAsync(PrivacyNotice? current, PrivacyNotice notice, DateTime nowUtc);

    Task<IReadOnlyList<PrivacyConsentRequest>> ListRequestsAsync(Guid privacyNoticeId, IReadOnlyCollection<Guid> patientIds);

    // A solicitação apresentada por último a um paciente, em qualquer versão, com o aviso carregado.
    Task<PrivacyConsentRequest?> GetLastRequestAsync(Guid patientId);

    Task AddRequestAsync(PrivacyConsentRequest request);

    Task<IReadOnlyList<PrivacyAcceptance>> ListAcceptancesAsync(Guid privacyNoticeId, IReadOnlyCollection<Guid> patientIds);

    // Aceites comprovados por uma mensagem do paciente, com o aviso carregado.
    Task<IReadOnlyList<PrivacyAcceptance>> ListAcceptancesByEvidenceAsync(Guid messageId);

    // Recusas comprovadas por uma mensagem do paciente, com o aviso carregado.
    Task<IReadOnlyList<PrivacyRefusal>> ListRefusalsByEvidenceAsync(Guid messageId);

    // Aceites e recusas de um paciente, com o aviso e quem manifestou.
    Task<IReadOnlyList<PrivacyAcceptance>> ListAcceptanceHistoryAsync(Guid patientId);
    Task<IReadOnlyList<PrivacyRefusal>> ListRefusalHistoryAsync(Guid patientId);

    Task AddAcceptanceAsync(PrivacyAcceptance acceptance);

    Task AddRefusalAsync(PrivacyRefusal refusal);

    // Pacientes ativos da clínica sem aceite desta versão, em ordem de nome.
    Task<IReadOnlyList<Patient>> ListPatientsWithoutAcceptanceAsync(PrivacyNotice notice, int skip, int take);

    Task<PatientGuardianship?> GetGuardianshipAsync(Guid dependentPatientId);

    Task<IReadOnlyList<PatientGuardianship>> ListGuardianshipsAsync(Guid guardianPatientId);

    Task AddGuardianshipAsync(PatientGuardianship guardianship);

    Task SaveChangesAsync();
}
