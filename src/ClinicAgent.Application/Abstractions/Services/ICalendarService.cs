namespace ClinicAgent.Application.Abstractions.Services;

public sealed record BusyPeriod(DateTime StartUtc, DateTime EndUtc);

// Agenda externa (Google Agenda) do profissional.
// O professionalId identifica qual conta Google conectada usar.
public interface ICalendarService
{
    Task<IReadOnlyList<BusyPeriod>> GetBusyPeriodsAsync(
        Guid professionalId,
        string calendarId,
        DateTime fromUtc,
        DateTime toUtc,
        CancellationToken cancellationToken = default);

    // Retorna o id do evento criado.
    Task<string> CreateEventAsync(
        Guid professionalId,
        string calendarId,
        CalendarEvent calendarEvent,
        CancellationToken cancellationToken = default);

    Task DeleteEventAsync(
        Guid professionalId,
        string calendarId,
        string eventId,
        CancellationToken cancellationToken = default);
}

// EventId: id definido por nós (ex.: derivado do id da consulta). Criar de novo com o mesmo id não
// duplica o evento: o serviço devolve o evento que já existe.
public sealed record CalendarEvent(
    string Title,
    string? Description,
    DateTime StartUtc,
    DateTime EndUtc,
    string? AttendeeEmail,
    string? EventId = null);

public static class CalendarEventIds
{
    // O Google aceita ids com letras a-v e dígitos (base32hex), de 5 a 1024 caracteres.
    // O Guid em hexadecimal minúsculo cabe nessa regra.
    public static string ForAppointment(Guid appointmentId) => $"ca{appointmentId:N}";
}

// O Google Agenda não respondeu ou recusou a operação.
public sealed class CalendarUnavailableException : Exception
{
    public CalendarUnavailableException(string message) : base(message)
    {
    }
}
