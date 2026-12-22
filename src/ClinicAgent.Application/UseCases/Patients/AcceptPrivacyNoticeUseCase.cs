using ClinicAgent.Application.Abstractions.Persistence;
using ClinicAgent.Domain.Entities;

namespace ClinicAgent.Application.UseCases.Patients;

// Registra o aceite do aviso de privacidade de quem já tem cadastro na clínica.
// Para dependente menor, quem aceita é o responsável. Repetir a chamada mantém a data do primeiro aceite.
public class AcceptPrivacyNoticeUseCase
{
    private readonly IPatientRepository _patientRepository;
    private readonly TimeProvider _timeProvider;

    public AcceptPrivacyNoticeUseCase(IPatientRepository patientRepository, TimeProvider timeProvider)
    {
        _patientRepository = patientRepository;
        _timeProvider = timeProvider;
    }

    public async Task<Patient> ExecuteAsync(Guid patientId, bool accepted)
    {
        var patient = await _patientRepository.GetByIdAsync(patientId)
            ?? throw new KeyNotFoundException("Paciente não encontrado.");

        if (!accepted)
            throw new InvalidOperationException(
                "Só é possível registrar o aceite de quem aceitou o aviso de privacidade.");

        patient.AcceptPrivacyNotice(_timeProvider.GetUtcNow().UtcDateTime);
        await _patientRepository.SaveChangesAsync();

        return patient;
    }
}
