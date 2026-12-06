namespace ClinicAgent.API.DTOs.Professionals;

public sealed class ProfessionalRequest
{
    public string FirstName { get; init; } = string.Empty;
    public string LastName { get; init; } = string.Empty;
    public string Specialty { get; init; } = string.Empty;
    public string Email { get; init; } = string.Empty;
    public string? GoogleCalendarId { get; init; }
}
