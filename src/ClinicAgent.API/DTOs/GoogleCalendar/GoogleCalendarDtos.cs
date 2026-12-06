using ClinicAgent.Application.UseCases.Professionals;

namespace ClinicAgent.API.DTOs.GoogleCalendar;

public sealed record GoogleCalendarConnectResponse(string AuthorizationUrl);

public sealed record GoogleCalendarStatusResponse(
    bool Connected,
    string? GoogleAccountEmail,
    DateTime? ConnectedAt,
    string? GoogleCalendarId)
{
    public static GoogleCalendarStatusResponse From(GoogleCalendarStatus status) =>
        new(status.Connected, status.GoogleAccountEmail, status.ConnectedAt, status.GoogleCalendarId);
}
