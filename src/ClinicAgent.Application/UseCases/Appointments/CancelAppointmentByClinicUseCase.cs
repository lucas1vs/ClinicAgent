using ClinicAgent.Application.Abstractions.Persistence;
using ClinicAgent.Application.Abstractions.Services;
using ClinicAgent.Domain.Enums;

namespace ClinicAgent.Application.UseCases.Appointments;

// Cancelamento feito pela clínica: sem prazo, e o paciente é avisado.
public class CancelAppointmentByClinicUseCase
{
    private readonly IAppointmentRepository _appointmentRepository;
    private readonly CalendarSync _calendarSync;
    private readonly IPatientNotificationService _notificationService;

    public CancelAppointmentByClinicUseCase(
        IAppointmentRepository appointmentRepository,
        CalendarSync calendarSync,
        IPatientNotificationService notificationService)
    {
        _appointmentRepository = appointmentRepository;
        _calendarSync = calendarSync;
        _notificationService = notificationService;
    }

    public async Task ExecuteAsync(Guid appointmentId)
    {
        var appointment = await _appointmentRepository.GetByIdAsync(appointmentId)
            ?? throw new KeyNotFoundException("Consulta não encontrada.");

        appointment.Cancel(CancellationSource.Clinic);

        await _calendarSync.RemoveEventAsync(appointment);
        await _appointmentRepository.SaveChangesAsync();

        await _notificationService.NotifyAppointmentCancelledByClinicAsync(appointment.AppointmentId);
    }
}
