namespace ClinicAgent.API.DTOs.Professionals;

public sealed class WorkingHoursRequest
{
    public DayOfWeek DayOfWeek { get; init; }

    // Formato "HH:mm", no fuso da clínica.
    public TimeOnly StartTime { get; init; }
    public TimeOnly EndTime { get; init; }
}

public sealed class SetGoogleCalendarRequest
{
    public string? GoogleCalendarId { get; init; }
}
