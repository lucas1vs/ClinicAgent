using ClinicAgent.Application.Abstractions.Persistence;
using ClinicAgent.Application.Abstractions.Services;

namespace ClinicAgent.Application.UseCases.Patients;

public class ResendPatientEmailCodeUseCase
{
    private readonly IEmailVerificationRepository _verificationRepository;
    private readonly IPatientRepository _patientRepository;
    private readonly IVerificationCodeService _codeService;
    private readonly IEmailService _emailService;
    private readonly TimeProvider _timeProvider;

    public ResendPatientEmailCodeUseCase(
        IEmailVerificationRepository verificationRepository,
        IPatientRepository patientRepository,
        IVerificationCodeService codeService,
        IEmailService emailService,
        TimeProvider timeProvider)
    {
        _verificationRepository = verificationRepository;
        _patientRepository = patientRepository;
        _codeService = codeService;
        _emailService = emailService;
        _timeProvider = timeProvider;
    }

    public async Task ExecuteAsync(Guid emailVerificationId)
    {
        var verification = await _verificationRepository.GetByIdAsync(emailVerificationId)
            ?? throw new KeyNotFoundException("Verificação não encontrada.");

        var patient = await _patientRepository.GetByIdAsync(verification.PatientId)
            ?? throw new KeyNotFoundException("Paciente não encontrado.");

        var code = _codeService.GenerateCode();

        verification.Renew(_codeService.HashCode(code), _timeProvider.GetUtcNow().UtcDateTime);

        await _verificationRepository.SaveChangesAsync();

        await _emailService.SendEmailVerificationCodeAsync(verification.Email, patient.FirstName, code);
    }
}
