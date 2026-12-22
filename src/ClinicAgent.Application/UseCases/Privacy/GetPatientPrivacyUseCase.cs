using ClinicAgent.Application.Abstractions.Persistence;
using ClinicAgent.Domain.Entities;

namespace ClinicAgent.Application.UseCases.Privacy;

public enum PatientPrivacyStatus
{
    // A clínica ainda não publicou um aviso.
    NoNotice,

    // Falta o aceite da versão vigente (nunca apresentado, sem resposta clara ou recusado).
    Pending,
    Accepted
}

public sealed record PatientPrivacy(
    Patient Patient,
    PatientPrivacyStatus Status,
    PrivacyNotice? CurrentNotice,
    PrivacyConsentRequest? CurrentRequest,
    PatientGuardianship? Guardianship,
    IReadOnlyList<PrivacyAcceptance> History);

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
        var history = await _privacyRepository.ListHistoryAsync(patientId);
        var request = notice is null
            ? null
            : (await _privacyRepository.ListRequestsAsync(notice.PrivacyNoticeId, [patientId])).SingleOrDefault();

        var status = notice is null ? PatientPrivacyStatus.NoNotice
            : history.Any(a => a.Covers(notice)) ? PatientPrivacyStatus.Accepted
            : PatientPrivacyStatus.Pending;

        return new PatientPrivacy(
            patient, status, notice, request, await _privacyRepository.GetGuardianshipAsync(patientId), history);
    }
}
