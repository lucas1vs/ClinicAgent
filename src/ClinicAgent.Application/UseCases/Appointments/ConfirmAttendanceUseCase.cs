using ClinicAgent.Application.Abstractions.Persistence;
using ClinicAgent.Domain.Entities;

namespace ClinicAgent.Application.UseCases.Appointments;

// Resposta do paciente ao lembrete: "vou comparecer".
public class ConfirmAttendanceUseCase
{
    private readonly IAppointmentRepository _appointmentRepository;
    private readonly IPatientContactAuthorizationRepository _authorizationRepository;
    private readonly TimeProvider _timeProvider;

    public ConfirmAttendanceUseCase(
        IAppointmentRepository appointmentRepository,
        IPatientContactAuthorizationRepository authorizationRepository,
        TimeProvider timeProvider)
    {
        _appointmentRepository = appointmentRepository;
        _authorizationRepository = authorizationRepository;
        _timeProvider = timeProvider;
    }

    public async Task<Appointment> ExecuteAsync(Guid appointmentId, Guid contactId)
    {
        var appointment = await AppointmentAccess.GetForContactAsync(
            _appointmentRepository, _authorizationRepository, appointmentId, contactId);

        appointment.AnswerReminder(_timeProvider.GetUtcNow().UtcDateTime);

        await _appointmentRepository.SaveChangesAsync();

        return appointment;
    }
}
