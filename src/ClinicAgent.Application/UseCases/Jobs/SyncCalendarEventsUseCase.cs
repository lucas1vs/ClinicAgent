using ClinicAgent.Application.Abstractions.Persistence;
using ClinicAgent.Application.UseCases.Appointments;
using ClinicAgent.Domain.Enums;

namespace ClinicAgent.Application.UseCases.Jobs;

// Tenta de novo o que ficou pendente no Google Agenda quando ele estava fora do ar.
public class SyncCalendarEventsUseCase
{
    private readonly IAppointmentRepository _appointmentRepository;
    private readonly CalendarSync _calendarSync;
    private readonly TimeProvider _timeProvider;

    public SyncCalendarEventsUseCase(
        IAppointmentRepository appointmentRepository,
        CalendarSync calendarSync,
        TimeProvider timeProvider)
    {
        _appointmentRepository = appointmentRepository;
        _calendarSync = calendarSync;
        _timeProvider = timeProvider;
    }

    public async Task<int> ExecuteAsync(CancellationToken cancellationToken = default)
    {
        var pending = await _appointmentRepository.ListCalendarOutOfSyncAsync(_timeProvider.GetUtcNow().UtcDateTime);
        var fixedCount = 0;

        foreach (var appointment in pending)
        {
            var ok = appointment.Status == AppointmentStatus.Confirmed
                ? await _calendarSync.AddEventAsync(
                    appointment, appointment.Professional, appointment.Service, appointment.Patient, cancellationToken)
                : await _calendarSync.RemoveEventAsync(appointment, cancellationToken);

            if (ok)
                fixedCount++;
        }

        if (fixedCount > 0)
            await _appointmentRepository.SaveChangesAsync();

        return fixedCount;
    }
}
