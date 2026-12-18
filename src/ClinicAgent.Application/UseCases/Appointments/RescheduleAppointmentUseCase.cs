using ClinicAgent.Application.Abstractions.Persistence;
using ClinicAgent.Application.Services.Scheduling;
using ClinicAgent.Domain.Entities;
using ClinicAgent.Domain.Policies;

namespace ClinicAgent.Application.UseCases.Appointments;

// Remarcação pedida pelo paciente. A consulta antiga vira Rescheduled e a nova já nasce
// confirmada, porque a IA só chama este caso de uso depois que o paciente confirma o novo horário.
public class RescheduleAppointmentUseCase
{
    private readonly IAppointmentRepository _appointmentRepository;
    private readonly IPatientContactAuthorizationRepository _authorizationRepository;
    private readonly IPatientRepository _patientRepository;
    private readonly IProfessionalRepository _professionalRepository;
    private readonly IServiceRepository _serviceRepository;
    private readonly IClinicRepository _clinicRepository;
    private readonly AvailabilityService _availabilityService;
    private readonly CalendarSync _calendarSync;
    private readonly TimeProvider _timeProvider;

    public RescheduleAppointmentUseCase(
        IAppointmentRepository appointmentRepository,
        IPatientContactAuthorizationRepository authorizationRepository,
        IPatientRepository patientRepository,
        IProfessionalRepository professionalRepository,
        IServiceRepository serviceRepository,
        IClinicRepository clinicRepository,
        AvailabilityService availabilityService,
        CalendarSync calendarSync,
        TimeProvider timeProvider)
    {
        _appointmentRepository = appointmentRepository;
        _authorizationRepository = authorizationRepository;
        _patientRepository = patientRepository;
        _professionalRepository = professionalRepository;
        _serviceRepository = serviceRepository;
        _clinicRepository = clinicRepository;
        _availabilityService = availabilityService;
        _calendarSync = calendarSync;
        _timeProvider = timeProvider;
    }

    public async Task<Appointment> ExecuteAsync(
        Guid appointmentId,
        Guid contactId,
        DateTime newStartUtc,
        string? idempotencyKey = null)
    {
        if (newStartUtc.Kind != DateTimeKind.Utc)
            throw new ArgumentException("O horário deve estar em UTC.");

        var current = await AppointmentAccess.GetForContactAsync(
            _appointmentRepository, _authorizationRepository, appointmentId, contactId);

        if (!current.IsActive)
            throw new InvalidOperationException("Só é possível remarcar uma consulta ativa.");

        var nowUtc = _timeProvider.GetUtcNow().UtcDateTime;

        if (nowUtc > current.StartAt.Subtract(SchedulingPolicy.PatientChangeDeadline))
            throw new InvalidOperationException(
                "Faltam menos de 4 horas para a consulta. Para remarcar, fale com a clínica.");

        var professional = await _professionalRepository.GetByIdWithWorkingHoursAsync(current.ProfessionalId)
            ?? throw new KeyNotFoundException("Profissional não encontrado.");
        var service = await _serviceRepository.GetByIdAsync(current.ServiceId)
            ?? throw new KeyNotFoundException("Serviço não encontrado.");
        var patient = await _patientRepository.GetByIdAsync(current.PatientId)
            ?? throw new KeyNotFoundException("Paciente não encontrado.");
        var clinic = await _clinicRepository.GetByIdAsync(professional.ClinicId)
            ?? throw new KeyNotFoundException("Clínica não encontrada.");

        var (dayStartUtc, dayEndUtc) = GetClinicDay(nowUtc, clinic.TimeZoneId);
        var reschedulesToday = await _appointmentRepository.CountReschedulesByPatientAsync(
            patient.PatientId, dayStartUtc, dayEndUtc);

        if (reschedulesToday >= SchedulingPolicy.MaxReschedulesPerPatientPerDay)
            throw new InvalidOperationException(
                "Limite de 2 remarcações por dia atingido. Para remarcar de novo, fale com a clínica.");

        if (!await _availabilityService.IsSlotAvailableAsync(
                professional, service, newStartUtc, ignoreAppointmentId: current.AppointmentId))
            throw new InvalidOperationException("Horário indisponível.");

        current.MarkAsRescheduled();
        await _calendarSync.RemoveEventAsync(current);

        var next = new Appointment(
            current.PatientId,
            contactId,
            current.ProfessionalId,
            current.ServiceId,
            newStartUtc,
            newStartUtc.Add(service.Duration),
            nowUtc);

        next.SetRescheduledFrom(current);

        if (idempotencyKey is not null)
            next.SetIdempotencyKey(idempotencyKey);
        next.Confirm();

        await _calendarSync.AddEventAsync(next, professional, service, patient);

        await _appointmentRepository.AddAsync(next);
        await _appointmentRepository.SaveChangesAsync();

        return next;
    }

    private static (DateTime StartUtc, DateTime EndUtc) GetClinicDay(DateTime nowUtc, string timeZoneId)
    {
        var timeZone = TimeZoneInfo.FindSystemTimeZoneById(timeZoneId);
        var localDate = DateOnly.FromDateTime(TimeZoneInfo.ConvertTimeFromUtc(nowUtc, timeZone));

        var start = TimeZoneInfo.ConvertTimeToUtc(localDate.ToDateTime(TimeOnly.MinValue), timeZone);
        var end = TimeZoneInfo.ConvertTimeToUtc(localDate.AddDays(1).ToDateTime(TimeOnly.MinValue), timeZone);

        return (start, end);
    }
}
