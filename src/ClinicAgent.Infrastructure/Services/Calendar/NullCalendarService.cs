using ClinicAgent.Application.Abstractions.Services;

namespace ClinicAgent.Infrastructure.Services.Calendar;

// Usado enquanto o Google Agenda não estiver configurado: não há eventos externos.
public class NullCalendarService : ICalendarService
{
    public Task<IReadOnlyList<BusyPeriod>> GetBusyPeriodsAsync(
        Guid professionalId, string calendarId, DateTime fromUtc, DateTime toUtc, CancellationToken cancellationToken = default) =>
        Task.FromResult<IReadOnlyList<BusyPeriod>>([]);

    public Task<string> CreateEventAsync(
        Guid professionalId, string calendarId, CalendarEvent calendarEvent, CancellationToken cancellationToken = default) =>
        Task.FromResult($"local-{Guid.NewGuid():N}");

    public Task DeleteEventAsync(
        Guid professionalId, string calendarId, string eventId, CancellationToken cancellationToken = default) =>
        Task.CompletedTask;
}
