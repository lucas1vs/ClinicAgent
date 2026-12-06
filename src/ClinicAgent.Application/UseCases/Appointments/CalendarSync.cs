using ClinicAgent.Application.Abstractions.Services;
using ClinicAgent.Domain.Entities;

namespace ClinicAgent.Application.UseCases.Appointments;

// Mantém o Google Agenda do profissional em dia com as consultas.
public class CalendarSync
{
    private readonly ICalendarService _calendarService;

    public CalendarSync(ICalendarService calendarService)
    {
        _calendarService = calendarService;
    }

    public async Task AddEventAsync(
        Appointment appointment,
        Professional professional,
        Service service,
        Patient patient)
    {
        if (professional.GoogleCalendarId is null)
            return;

        var eventId = await _calendarService.CreateEventAsync(
            professional.GoogleCalendarId,
            new CalendarEvent(
                $"{service.Name} - {patient.FirstName} {patient.LastName}",
                "Agendado pelo ClinicAgent.",
                appointment.StartAt,
                appointment.EndAt,
                patient.Email));

        appointment.SetGoogleEvent(professional.GoogleCalendarId, eventId);
    }

    public async Task RemoveEventAsync(Appointment appointment)
    {
        if (appointment.GoogleCalendarId is null || appointment.GoogleEventId is null)
            return;

        await _calendarService.DeleteEventAsync(appointment.GoogleCalendarId, appointment.GoogleEventId);

        appointment.ClearGoogleEvent();
    }
}
