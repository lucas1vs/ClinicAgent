using ClinicAgent.Application.Abstractions.Persistence;
using ClinicAgent.Application.Abstractions.Services;

namespace ClinicAgent.Application.UseCases.Patients;

public class VerifyPatientEmailUseCase
{
    private readonly IEmailVerificationRepository _verificationRepository;
    private readonly IPatientRepository _patientRepository;
    private readonly IVerificationCodeService _codeService;
    private readonly TimeProvider _timeProvider;

    public VerifyPatientEmailUseCase(
        IEmailVerificationRepository verificationRepository,
        IPatientRepository patientRepository,
        IVerificationCodeService codeService,
        TimeProvider timeProvider)
    {
        _verificationRepository = verificationRepository;
        _patientRepository = patientRepository;
        _codeService = codeService;
        _timeProvider = timeProvider;
    }

    public async Task<Guid> ExecuteAsync(Guid emailVerificationId, string code)
    {
        if (emailVerificationId == Guid.Empty)
            throw new ArgumentException("A verificação é obrigatória.", nameof(emailVerificationId));

        if (string.IsNullOrWhiteSpace(code))
            throw new ArgumentException("O código de verificação é obrigatório.", nameof(code));

        var verification = await _verificationRepository.GetByIdAsync(emailVerificationId)
            ?? throw new KeyNotFoundException("Verificação não encontrada.");

        var nowUtc = _timeProvider.GetUtcNow().UtcDateTime;

        if (!verification.CanAttemptVerification(nowUtc))
            throw new InvalidOperationException(
                "Este código expirou, já foi usado ou atingiu o limite de tentativas. Peça um novo código.");

        if (!_codeService.VerifyCode(code.Trim(), verification.CodeHash))
        {
            verification.RegisterFailedAttempt();
            await _verificationRepository.SaveChangesAsync();

            throw new InvalidOperationException("Código de verificação inválido.");
        }

        var patient = await _patientRepository.GetByIdAsync(verification.PatientId)
            ?? throw new KeyNotFoundException("Paciente não encontrado.");

        // Se o e-mail mudou depois que o código foi enviado, o código não vale mais.
        if (patient.Email != verification.Email)
            throw new InvalidOperationException("O e-mail do cadastro mudou. Peça um novo código.");

        verification.MarkAsVerified(nowUtc);
        patient.MarkEmailAsVerified();

        await _verificationRepository.SaveChangesAsync();

        return patient.PatientId;
    }
}
