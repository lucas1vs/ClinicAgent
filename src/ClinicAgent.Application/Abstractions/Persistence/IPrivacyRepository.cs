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

    Task<PrivacyConsentRequest?> GetRequestByRefusalMessageAsync(Guid messageId);

    Task AddRequestAsync(PrivacyConsentRequest request);

    Task<IReadOnlyList<PrivacyAcceptance>> ListAcceptancesAsync(Guid privacyNoticeId, IReadOnlyCollection<Guid> patientIds);

    // Aceites comprovados por uma mensagem do paciente, com o aviso carregado.
    Task<IReadOnlyList<PrivacyAcceptance>> ListAcceptancesByEvidenceAsync(Guid messageId);

    // Histórico de um paciente, do mais novo para o mais antigo, com o aviso e quem manifestou.
    Task<IReadOnlyList<PrivacyAcceptance>> ListHistoryAsync(Guid patientId);

    Task AddAcceptanceAsync(PrivacyAcceptance acceptance);

    // Pacientes ativos da clínica sem aceite desta versão, em ordem de nome.
    Task<IReadOnlyList<Patient>> ListPatientsWithoutAcceptanceAsync(PrivacyNotice notice, int skip, int take);

    Task<PatientGuardianship?> GetGuardianshipAsync(Guid dependentPatientId);

    Task<IReadOnlyList<PatientGuardianship>> ListGuardianshipsAsync(Guid guardianPatientId);

    Task AddGuardianshipAsync(PatientGuardianship guardianship);

    Task SaveChangesAsync();
}
