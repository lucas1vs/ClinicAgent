using ClinicAgent.Application.Abstractions.Persistence;
using ClinicAgent.Application.Abstractions.Services;
using ClinicAgent.Domain.Entities;
using ClinicAgent.Domain.Enums;
using ClinicAgent.Domain.ValueObjects;
using FluentValidation;

namespace ClinicAgent.Application.UseCases.Patients;

public sealed record RegisterDependentCommand(
    Guid ClinicId,
    Guid GuardianPatientId,
    Guid GuardianContactId,
    PatientRelationship Relationship,
    string FirstName,
    string LastName,
    string Cpf,
    DateOnly BirthDate);

// Um responsável com cadastro confirmado registra um filho menor de idade.
// O dependente fica autorizado para o número do responsável e não precisa de e-mail próprio.
// O responsável legal é um cadastro específico, nunca "algum adulto com este telefone". O aceite do aviso de
// privacidade não é herdado: o responsável responde pelo dependente na conversa.
// Dependentes adultos precisam aprovar pelo próprio WhatsApp e entram junto com essa integração.
public class RegisterDependentUseCase
{
    private readonly IPatientRepository _patientRepository;
    private readonly IContactRepository _contactRepository;
    private readonly IPatientContactAuthorizationRepository _authorizationRepository;
    private readonly IPrivacyRepository _privacyRepository;
    private readonly ICpfProtector _cpfProtector;
    private readonly IValidator<Patient> _validator;
    private readonly TimeProvider _timeProvider;

    public RegisterDependentUseCase(
        IPatientRepository patientRepository,
        IContactRepository contactRepository,
        IPatientContactAuthorizationRepository authorizationRepository,
        IPrivacyRepository privacyRepository,
        ICpfProtector cpfProtector,
        IValidator<Patient> validator,
        TimeProvider timeProvider)
    {
        _patientRepository = patientRepository;
        _contactRepository = contactRepository;
        _authorizationRepository = authorizationRepository;
        _privacyRepository = privacyRepository;
        _cpfProtector = cpfProtector;
        _validator = validator;
        _timeProvider = timeProvider;
    }

    public async Task<Guid> ExecuteAsync(RegisterDependentCommand command)
    {
        ArgumentNullException.ThrowIfNull(command);

        var contact = await _contactRepository.GetByIdAsync(command.GuardianContactId)
            ?? throw new KeyNotFoundException("Contato não encontrado.");

        var authorizations = (await _authorizationRepository.ListAuthorizationsAsync(contact.ContactId))
            .Where(a => a.Patient.ClinicId == command.ClinicId)
            .ToList();

        // Contato sem paciente nesta clínica: mesmo erro de contato inexistente, para não revelar
        // que ele é usado em outra clínica.
        if (authorizations.Count == 0)
            throw new KeyNotFoundException("Contato não encontrado.");

        // O responsável é o cadastro informado, e o telefone tem que ser o dele próprio.
        var guardian = authorizations
            .SingleOrDefault(a => a.PatientId == command.GuardianPatientId && a.RequestedByContactId is null)?.Patient
            ?? throw new KeyNotFoundException("Responsável não encontrado neste contato.");

        var nowUtc = _timeProvider.GetUtcNow().UtcDateTime;
        var today = DateOnly.FromDateTime(nowUtc);

        if (!guardian.IsEmailVerified || guardian.IsMinor(today))
            throw new InvalidOperationException(
                "Para cadastrar um dependente, o responsável precisa ter o cadastro confirmado.");

        var cpf = Cpf.Normalize(command.Cpf);
        var cpfHmac = _cpfProtector.ComputeHmac(cpf);

        if (await _patientRepository.GetByCpfHmacAsync(command.ClinicId, cpfHmac) is not null)
            throw new InvalidOperationException(
                "Este CPF já possui cadastro. Se precisar de ajuda, fale com a clínica.");

        var dependent = new Patient(
            command.FirstName.Trim(),
            command.LastName.Trim(),
            cpfHmac,
            _cpfProtector.Encrypt(cpf));

        dependent.AssignToClinic(command.ClinicId);
        dependent.SetBirthDate(command.BirthDate, today);

        if (!dependent.IsMinor(today))
            throw new InvalidOperationException(
                "Dependentes maiores de idade precisam aprovar o vínculo pelo próprio WhatsApp.");

        await _validator.ValidateAndThrowAsync(dependent);

        var authorization = new PatientContactAuthorization(
            dependent.PatientId, contact.ContactId, contact.ContactId);
        authorization.Accept();

        var guardianship = new PatientGuardianship(dependent, guardian, command.Relationship, nowUtc);

        await _patientRepository.AddAsync(dependent);
        await _privacyRepository.AddGuardianshipAsync(guardianship);
        await _authorizationRepository.AddAsync(authorization);
        await _patientRepository.SaveChangesAsync();

        return dependent.PatientId;
    }
}
