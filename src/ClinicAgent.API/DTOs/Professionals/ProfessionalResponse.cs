using ClinicAgent.Domain.Entities;

namespace ClinicAgent.API.DTOs.Professionals;

public sealed record WorkingHoursResponse(
    Guid WorkingHoursId,
    DayOfWeek DayOfWeek,
    TimeOnly StartTime,
    TimeOnly EndTime)
{
    public static WorkingHoursResponse From(WorkingHours w) =>
        new(w.WorkingHoursId, w.DayOfWeek, w.StartTime, w.EndTime);
}

public sealed record ProfessionalResponse(
    Guid ProfessionalId,
    Guid ClinicId,
    string FirstName,
    string LastName,
    string Specialty,
    string Email,
    string? GoogleCalendarId,
    bool IsActive,
    IReadOnlyList<WorkingHoursResponse> WorkingHours)
{
    public static ProfessionalResponse From(Professional p) => new(
        p.ProfessionalId, p.ClinicId, p.FirstName, p.LastName, p.Specialty, p.Email,
        p.GoogleCalendarId, p.IsActive,
        p.WorkingHours
            .OrderBy(w => w.DayOfWeek).ThenBy(w => w.StartTime)
            .Select(WorkingHoursResponse.From)
            .ToList());
}
