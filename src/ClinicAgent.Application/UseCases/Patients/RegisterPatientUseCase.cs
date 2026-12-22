using ClinicAgent.Application.Abstractions.Persistence;
using ClinicAgent.Application.Abstractions.Services;
using ClinicAgent.Domain.Entities;
using ClinicAgent.Domain.ValueObjects;
using FluentValidation;

namespace ClinicAgent.Application.UseCases.Patients;

public sealed record RegisterPatientCommand(
    Guid ClinicId,
    string PhoneNumber,
    string FirstName,
    string LastName,
    string Cpf,
    string Email,
    DateOnly? BirthDate,
    bool PrivacyNoticeAccepted);

public sealed record RegisterPatientResult(
    Guid PatientId,
    Guid ContactId,
    Guid EmailVerificationId);

// Cadastro do próprio paciente pelo número de WhatsApp dele.
// O e-mail é obrigatório e precisa ser confirmado com um código antes da primeira marcação.
public class RegisterPatientUseCase
{
    private readonly IPatientRepository _patientRepository;
    private readonly IContactRepository _contactRepository;
    private readonly IPatientContactAuthorizationRepository _authorizationRepository;
    private readonly IEmailVerificationRepository _verificationRepository;
    private readonly ICpfProtector _cpfProtector;
    private readonly IVerificationCodeService _codeService;
    private readonly IEmailService _emailService;
    private readonly IValidator<Patient> _validator;
    private readonly TimeProvider _timeProvider;

    public RegisterPatientUseCase(
        IPatientRepository patientRepository,
        IContactRepository contactRepository,
        IPatientContactAuthorizationRepository authorizationRepository,
        IEmailVerificationRepository verificationRepository,
        ICpfProtector cpfProtector,
        IVerificationCodeService codeService,
        IEmailService emailService,
        IValidator<Patient> validator,
        TimeProvider timeProvider)
    {
        _patientRepository = patientRepository;
        _contactRepository = contactRepository;
        _authorizationRepository = authorizationRepository;
        _verificationRepository = verificationRepository;
        _cpfProtector = cpfProtector;
        _codeService = codeService;
        _emailService = emailService;
        _validator = validator;
        _timeProvider = timeProvider;
    }

    public async Task<RegisterPatientResult> ExecuteAsync(RegisterPatientCommand command)
    {
        ArgumentNullException.ThrowIfNull(command);

        if (!command.PrivacyNoticeAccepted)
            throw new InvalidOperationException(
                "É preciso aceitar o aviso de privacidade para continuar o cadastro.");

        if (string.IsNullOrWhiteSpace(command.Email))
            throw new ArgumentException("O e-mail é obrigatório.");

        if (string.IsNullOrWhiteSpace(command.PhoneNumber))
            throw new ArgumentException("O número de WhatsApp é obrigatório.");

        var cpf = Cpf.Normalize(command.Cpf);
        var cpfHmac = _cpfProtector.ComputeHmac(cpf);

        // Um CPF só pode ter um cadastro por clínica. Não dizemos de quem é, para não expor dados.
        if (await _patientRepository.GetByCpfHmacAsync(command.ClinicId, cpfHmac) is not null)
            throw new InvalidOperationException(
                "Este CPF já possui cadastro. Se precisar de ajuda, fale com a clínica.");

        var nowUtc = _timeProvider.GetUtcNow().UtcDateTime;
        var today = DateOnly.FromDateTime(nowUtc);

        var patient = new Patient(
            command.FirstName.Trim(),
            command.LastName.Trim(),
            cpfHmac,
            _cpfProtector.Encrypt(cpf));

        patient.AssignToClinic(command.ClinicId);
        patient.SetEmail(command.Email);
        patient.AcceptPrivacyNotice(nowUtc);

        if (command.BirthDate is { } birthDate)
        {
            patient.SetBirthDate(birthDate, today);

            if (patient.IsMinor(today))
                throw new InvalidOperationException(
                    "Menores de idade são cadastrados como dependentes de um responsável.");
        }

        await _validator.ValidateAndThrowAsync(patient);

        var contact = await _contactRepository.GetByPhoneNumberAsync(command.PhoneNumber.Trim());

        if (contact is null)
        {
            contact = new Contact(command.PhoneNumber.Trim());
            await _contactRepository.AddAsync(contact);
        }

        // O próprio número do paciente já nasce autorizado.
        var authorization = new PatientContactAuthorization(patient.PatientId, contact.ContactId, null);
        authorization.Accept();

        var code = _codeService.GenerateCode();
        var verification = new EmailVerification(
            patient.PatientId, patient.Email!, _codeService.HashCode(code), nowUtc);

        await _patientRepository.AddAsync(patient);
        await _authorizationRepository.AddAsync(authorization);
        await _verificationRepository.AddAsync(verification);
        await _patientRepository.SaveChangesAsync();

        await _emailService.SendEmailVerificationCodeAsync(patient.Email!, patient.FirstName, code);

        return new RegisterPatientResult(patient.PatientId, contact.ContactId, verification.EmailVerificationId);
    }
}
