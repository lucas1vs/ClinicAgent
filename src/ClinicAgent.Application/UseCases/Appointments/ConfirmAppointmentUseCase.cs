using ClinicAgent.Application.Abstractions.Persistence;
using ClinicAgent.Domain.Entities;

namespace ClinicAgent.Application.UseCases.Appointments;

public class ConfirmAppointmentUseCase
{
    private readonly IAppointmentRepository _appointmentRepository;
    private readonly IPatientContactAuthorizationRepository _authorizationRepository;
    private readonly IPatientRepository _patientRepository;
    private readonly IProfessionalRepository _professionalRepository;
    private readonly IServiceRepository _serviceRepository;
    private readonly CalendarSync _calendarSync;
    private readonly TimeProvider _timeProvider;

    public ConfirmAppointmentUseCase(
        IAppointmentRepository appointmentRepository,
        IPatientContactAuthorizationRepository authorizationRepository,
        IPatientRepository patientRepository,
        IProfessionalRepository professionalRepository,
        IServiceRepository serviceRepository,
        CalendarSync calendarSync,
        TimeProvider timeProvider)
    {
        _appointmentRepository = appointmentRepository;
        _authorizationRepository = authorizationRepository;
        _patientRepository = patientRepository;
        _professionalRepository = professionalRepository;
        _serviceRepository = serviceRepository;
        _calendarSync = calendarSync;
        _timeProvider = timeProvider;
    }

    public async Task<Appointment> ExecuteAsync(Guid appointmentId, Guid contactId)
    {
        var appointment = await AppointmentAccess.GetForContactAsync(
            _appointmentRepository, _authorizationRepository, appointmentId, contactId);

        var nowUtc = _timeProvider.GetUtcNow().UtcDateTime;

        if (appointment.Status == Domain.Enums.AppointmentStatus.Pending &&
            nowUtc > appointment.HoldExpiresAt)
        {
            appointment.MarkAsExpired();
            await _appointmentRepository.SaveChangesAsync();

            throw new InvalidOperationException(
                "A reserva expirou. Escolha um novo horário.");
        }

        appointment.Confirm();

        var patient = await _patientRepository.GetByIdAsync(appointment.PatientId)
            ?? throw new KeyNotFoundException("Paciente não encontrado.");
        var professional = await _professionalRepository.GetByIdAsync(appointment.ProfessionalId)
            ?? throw new KeyNotFoundException("Profissional não encontrado.");
        var service = await _serviceRepository.GetByIdAsync(appointment.ServiceId)
            ?? throw new KeyNotFoundException("Serviço não encontrado.");

        await _calendarSync.AddEventAsync(appointment, professional, service, patient);

        await _appointmentRepository.SaveChangesAsync();

        return appointment;
    }
}
