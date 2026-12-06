namespace ClinicAgent.API.DTOs.Schedule;

public sealed class ScheduleBlockRequest
{
    public Guid ProfessionalId { get; init; }

    // Em UTC.
    public DateTime StartAt { get; init; }
    public DateTime EndAt { get; init; }

    public string Reason { get; init; } = string.Empty;
}

public sealed record ScheduleBlockResponse(
    Guid ScheduleBlockId,
    Guid ProfessionalId,
    DateTime StartAt,
    DateTime EndAt,
    string Reason,
    IReadOnlyList<Guid> CancelledAppointmentIds);
