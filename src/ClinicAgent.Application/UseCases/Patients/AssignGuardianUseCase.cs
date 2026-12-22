using ClinicAgent.Application.Abstractions.Persistence;
using ClinicAgent.Domain.Entities;
using ClinicAgent.Domain.Enums;

namespace ClinicAgent.Application.UseCases.Patients;

// Informa o responsável legal de um dependente que já estava cadastrado sem um. Não registra aceite: o
// responsável ainda precisa responder ao aviso pela conversa.
public sealed class AssignGuardianUseCase
{
    private readonly IPatientRepository _patientRepository;
    private readonly IPatientContactAuthorizationRepository _authorizationRepository;
    private readonly IPrivacyRepository _privacyRepository;
    private readonly TimeProvider _timeProvider;

    public AssignGuardianUseCase(
        IPatientRepository patientRepository,
        IPatientContactAuthorizationRepository authorizationRepository,
        IPrivacyRepository privacyRepository,
        TimeProvider timeProvider)
    {
        _patientRepository = patientRepository;
        _authorizationRepository = authorizationRepository;
        _privacyRepository = privacyRepository;
        _timeProvider = timeProvider;
    }

    public async Task ExecuteAsync(
        Guid clinicId, Guid dependentPatientId, Guid guardianPatientId, PatientRelationship relationship)
    {
        var dependent = await FindAsync(clinicId, dependentPatientId, "Paciente não encontrado.");
        var guardian = await FindAsync(clinicId, guardianPatientId, "Responsável não encontrado.");

        if (await _privacyRepository.GetGuardianshipAsync(dependentPatientId) is not null)
            throw new InvalidOperationException("Este paciente já tem um responsável cadastrado.");

        var guardianship = new PatientGuardianship(
            dependent, guardian, relationship, _timeProvider.GetUtcNow().UtcDateTime);

        // O telefone próprio do responsável precisa já estar autorizado para o dependente.
        if (!await _authorizationRepository.SharesOwnContactAsync(guardianPatientId, dependentPatientId))
            throw new InvalidOperationException("O telefone do responsável não está autorizado para este paciente.");

        await _privacyRepository.AddGuardianshipAsync(guardianship);
        await _privacyRepository.SaveChangesAsync();
    }

    private async Task<Patient> FindAsync(Guid clinicId, Guid patientId, string notFound)
    {
        var patient = await _patientRepository.GetByIdAsync(patientId);

        return patient is not null && patient.ClinicId == clinicId ? patient : throw new KeyNotFoundException(notFound);
    }
}
