using ClinicAgent.Application.Abstractions.Persistence;
using ClinicAgent.Domain.Enums;
using ClinicAgent.Domain.Policies;

namespace ClinicAgent.Application.UseCases.Appointments;

// Cancelamento pedido pelo paciente: só até 4 horas antes.
public class CancelAppointmentUseCase
{
    private readonly IAppointmentRepository _appointmentRepository;
    private readonly IPatientContactAuthorizationRepository _authorizationRepository;
    private readonly CalendarSync _calendarSync;
    private readonly TimeProvider _timeProvider;

    public CancelAppointmentUseCase(
        IAppointmentRepository appointmentRepository,
        IPatientContactAuthorizationRepository authorizationRepository,
        CalendarSync calendarSync,
        TimeProvider timeProvider)
    {
        _appointmentRepository = appointmentRepository;
        _authorizationRepository = authorizationRepository;
        _calendarSync = calendarSync;
        _timeProvider = timeProvider;
    }

    public async Task ExecuteAsync(Guid appointmentId, Guid contactId)
    {
        var appointment = await AppointmentAccess.GetForContactAsync(
            _appointmentRepository, _authorizationRepository, appointmentId, contactId);

        var nowUtc = _timeProvider.GetUtcNow().UtcDateTime;

        if (nowUtc > appointment.StartAt.Subtract(SchedulingPolicy.PatientChangeDeadline))
            throw new InvalidOperationException(
                "Faltam menos de 4 horas para a consulta. Para cancelar, fale com a clínica.");

        appointment.Cancel(CancellationSource.Patient);

        await _calendarSync.RemoveEventAsync(appointment);
        await _appointmentRepository.SaveChangesAsync();
    }
}
