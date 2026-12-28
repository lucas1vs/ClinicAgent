using ClinicAgent.Application.Abstractions.Persistence;
using ClinicAgent.Application.Services.Scheduling;
using ClinicAgent.Domain.Entities;

namespace ClinicAgent.Application.UseCases.Appointments;

// CitedPatients: pacientes que o próprio contato identificou pelo nome, segundo o servidor. ChosenByStaff: a equipe logada
// escolheu o cadastro. Quem não informa nada fica com a regra mais restrita (PatientIdentity).
public sealed record BookAppointmentCommand(
    Guid PatientId,
    Guid ContactId,
    Guid ProfessionalId,
    Guid ServiceId,
    DateTime StartUtc,
    string? IdempotencyKey = null,
    IReadOnlyCollection<Guid>? CitedPatients = null,
    bool ChosenByStaff = false);

// Cria a consulta como Pending, reservando o horário por 30 minutos até o paciente confirmar.
public class BookAppointmentUseCase
{
    private readonly IPatientRepository _patientRepository;
    private readonly IPatientContactAuthorizationRepository _authorizationRepository;
    private readonly IProfessionalRepository _professionalRepository;
    private readonly IServiceRepository _serviceRepository;
    private readonly IAppointmentRepository _appointmentRepository;
    private readonly AvailabilityService _availabilityService;
    private readonly TimeProvider _timeProvider;

    public BookAppointmentUseCase(
        IPatientRepository patientRepository,
        IPatientContactAuthorizationRepository authorizationRepository,
        IProfessionalRepository professionalRepository,
        IServiceRepository serviceRepository,
        IAppointmentRepository appointmentRepository,
        AvailabilityService availabilityService,
        TimeProvider timeProvider)
    {
        _patientRepository = patientRepository;
        _authorizationRepository = authorizationRepository;
        _professionalRepository = professionalRepository;
        _serviceRepository = serviceRepository;
        _appointmentRepository = appointmentRepository;
        _availabilityService = availabilityService;
        _timeProvider = timeProvider;
    }

    public async Task<Appointment> ExecuteAsync(BookAppointmentCommand command)
    {
        ArgumentNullException.ThrowIfNull(command);

        if (command.StartUtc.Kind != DateTimeKind.Utc)
            throw new ArgumentException("O horário deve estar em UTC.");

        var patient = await _patientRepository.GetByIdAsync(command.PatientId)
            ?? throw new KeyNotFoundException("Paciente não encontrado.");

        if (!patient.IsActive)
            throw new InvalidOperationException("Paciente inativo.");

        if (!await _authorizationRepository.IsContactAuthorizedAsync(patient.PatientId, command.ContactId))
            throw new InvalidOperationException("Este contato não está autorizado a marcar para o paciente.");

        // Antes de consultar a agenda e de gravar qualquer coisa.
        if (!command.ChosenByStaff)
            PatientIdentity.EnsureIdentified(
                patient, await _authorizationRepository.ListAuthorizedPatientsAsync(command.ContactId), command.CitedPatients ?? []);

        // Dependente menor é marcado pelo responsável, que já confirmou o próprio e-mail.
        var today = DateOnly.FromDateTime(_timeProvider.GetUtcNow().UtcDateTime);

        if (!patient.IsEmailVerified && !patient.IsMinor(today))
            throw new InvalidOperationException("O e-mail do paciente precisa ser confirmado antes de marcar.");

        var professional = await _professionalRepository.GetByIdWithWorkingHoursAsync(command.ProfessionalId)
            ?? throw new KeyNotFoundException("Profissional não encontrado.");

        // Paciente e profissional precisam ser da mesma clínica.
        if (patient.ClinicId != professional.ClinicId)
            throw new KeyNotFoundException("Profissional não encontrado.");

        if (!professional.IsActive)
            throw new InvalidOperationException("Profissional inativo.");

        var service = await _serviceRepository.GetByIdAsync(command.ServiceId)
            ?? throw new KeyNotFoundException("Serviço não encontrado.");

        if (!service.IsActive || service.ClinicId != professional.ClinicId)
            throw new InvalidOperationException("Serviço indisponível.");

        if (!await _availabilityService.IsSlotAvailableAsync(professional, service, command.StartUtc))
            throw new InvalidOperationException("Horário indisponível.");

        var appointment = new Appointment(
            patient.PatientId,
            command.ContactId,
            professional.ProfessionalId,
            service.ServiceId,
            command.StartUtc,
            command.StartUtc.Add(service.Duration),
            _timeProvider.GetUtcNow().UtcDateTime);

        if (command.IdempotencyKey is not null)
            appointment.SetIdempotencyKey(command.IdempotencyKey);

        await _appointmentRepository.AddAsync(appointment);
        await _appointmentRepository.SaveChangesAsync();

        return appointment;
    }
}
