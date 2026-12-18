using ClinicAgent.Application.Abstractions.Services;
using ClinicAgent.Domain.Entities;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace ClinicAgent.Application.UseCases.Appointments;

// Mantém o Google Agenda do profissional em dia com as consultas.
// O banco é a fonte da verdade das consultas: se o Google falhar, a operação do paciente segue
// e a rotina automática tenta de novo (consulta confirmada sem evento, ou cancelada com evento).
// O id do evento vem do id da consulta: se a aplicação cair depois de criar o evento e antes de gravar
// no banco, a nova tentativa encontra o mesmo evento em vez de criar outro.
public class CalendarSync
{
    private readonly ICalendarService _calendarService;
    private readonly ILogger<CalendarSync> _logger;

    public CalendarSync(ICalendarService calendarService, ILogger<CalendarSync>? logger = null)
    {
        _calendarService = calendarService;
        _logger = logger ?? NullLogger<CalendarSync>.Instance;
    }

    public async Task<bool> AddEventAsync(
        Appointment appointment,
        Professional professional,
        Service service,
        Patient patient,
        CancellationToken cancellationToken = default)
    {
        if (professional.GoogleCalendarId is null || appointment.GoogleEventId is not null)
            return true;

        try
        {
            var eventId = await _calendarService.CreateEventAsync(
                professional.ProfessionalId,
                professional.GoogleCalendarId,
                new CalendarEvent(
                    $"{service.Name} - {patient.FirstName} {patient.LastName}",
                    "Agendado pelo ClinicAgent.",
                    appointment.StartAt,
                    appointment.EndAt,
                    patient.Email,
                    CalendarEventIds.ForAppointment(appointment.AppointmentId)),
                cancellationToken);

            appointment.SetGoogleEvent(professional.GoogleCalendarId, eventId);
            return true;
        }
        catch (CalendarUnavailableException exception)
        {
            _logger.LogWarning(exception,
                "Evento da consulta {AppointmentId} não criado no Google Agenda; será tentado de novo.",
                appointment.AppointmentId);
            return false;
        }
    }

    public async Task<bool> RemoveEventAsync(Appointment appointment, CancellationToken cancellationToken = default)
    {
        if (appointment.GoogleCalendarId is null || appointment.GoogleEventId is null)
            return true;

        try
        {
            await _calendarService.DeleteEventAsync(
                appointment.ProfessionalId,
                appointment.GoogleCalendarId, appointment.GoogleEventId, cancellationToken);

            appointment.ClearGoogleEvent();
            return true;
        }
        catch (CalendarUnavailableException exception)
        {
            _logger.LogWarning(exception,
                "Evento da consulta {AppointmentId} não removido do Google Agenda; será tentado de novo.",
                appointment.AppointmentId);
            return false;
        }
    }
}
