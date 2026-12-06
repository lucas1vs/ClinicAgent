namespace ClinicAgent.API.DTOs.Appointments;

public sealed class BookAppointmentRequest
{
    public Guid PatientId { get; init; }
    public Guid ContactId { get; init; }
    public Guid ProfessionalId { get; init; }
    public Guid ServiceId { get; init; }

    // Em UTC (ex.: 2026-12-10T13:00:00Z).
    public DateTime StartAt { get; init; }
}

public sealed class AppointmentContactRequest
{
    public Guid ContactId { get; init; }
}

public sealed class RescheduleAppointmentRequest
{
    public Guid ContactId { get; init; }

    // Em UTC.
    public DateTime NewStartAt { get; init; }
}
