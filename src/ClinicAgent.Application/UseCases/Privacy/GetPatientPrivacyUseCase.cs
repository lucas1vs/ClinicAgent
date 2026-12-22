using ClinicAgent.Application.Abstractions.Persistence;
using ClinicAgent.Domain.Entities;

namespace ClinicAgent.Application.UseCases.Privacy;

public enum PatientPrivacyStatus
{
    // A clínica ainda não publicou um aviso.
    NoNotice,

    // Falta o aceite da versão vigente (nunca apresentado, sem resposta clara ou recusado).
    Pending,
    Accepted,

    // O texto vigente foi alterado fora do sistema (o hash não confere). Não é uma resposta do paciente: nada pode
    // ser dado como aceito até a clínica publicar uma nova versão.
    NoticeCompromised
}

// Status: situação na versão vigente. LastRequest: a última apresentação, em qualquer versão, e o estado dela.
// History: aceites e recusas, do mais antigo para o mais novo. Uma recusa no histórico não é o estado atual.
public sealed record PatientPrivacy(
    Patient Patient,
    PatientPrivacyStatus Status,
    PrivacyNotice? CurrentNotice,
    PrivacyConsentRequest? LastRequest,
    PatientGuardianship? Guardianship,
    IReadOnlyList<PrivacyManifestationEvent> History);

// Situação e histórico de um paciente, para a equipe consultar. Não altera nada.
public sealed class GetPatientPrivacyUseCase
{
    private readonly IPatientRepository _patientRepository;
    private readonly IPrivacyRepository _privacyRepository;

    public GetPatientPrivacyUseCase(IPatientRepository patientRepository, IPrivacyRepository privacyRepository)
    {
        _patientRepository = patientRepository;
        _privacyRepository = privacyRepository;
    }

    public async Task<PatientPrivacy> ExecuteAsync(Guid clinicId, Guid patientId)
    {
        var patient = await _patientRepository.GetByIdAsync(patientId);

        if (patient is null || patient.ClinicId != clinicId)
            throw new KeyNotFoundException("Paciente não encontrado.");

        var notice = await _privacyRepository.GetCurrentNoticeAsync(clinicId);
        var acceptances = await _privacyRepository.ListAcceptanceHistoryAsync(patientId);
        var refusals = await _privacyRepository.ListRefusalHistoryAsync(patientId);

        var status = notice is null ? PatientPrivacyStatus.NoNotice
            : !notice.HasIntactContent ? PatientPrivacyStatus.NoticeCompromised
            : acceptances.Any(a => a.Covers(notice)) ? PatientPrivacyStatus.Accepted
            : PatientPrivacyStatus.Pending;

        return new PatientPrivacy(
            patient,
            status,
            notice,
            await _privacyRepository.GetLastRequestAsync(patientId),
            await _privacyRepository.GetGuardianshipAsync(patientId),
            acceptances.Concat<PrivacyManifestationEvent>(refusals)
                .OrderBy(e => e.OccurredAt)
                .ThenBy(e => e.RecordedAt)
                .ToList());
    }
}
