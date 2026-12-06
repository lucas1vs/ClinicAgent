using ClinicAgent.Application.Services.Scheduling;
using ClinicAgent.Domain.Entities;

namespace ClinicAgent.API.DTOs.Appointments;

public sealed record AppointmentResponse(
    Guid AppointmentId,
    Guid PatientId,
    Guid ProfessionalId,
    Guid ServiceId,
    DateTime StartAt,
    DateTime EndAt,
    string Status,
    DateTime HoldExpiresAt,
    Guid? RescheduledFromAppointmentId,
    DateTime? ReminderSentAt,
    DateTime? ReminderAnsweredAt,
    bool ReminderUnanswered,
    bool SyncedWithGoogleCalendar)
{
    public static AppointmentResponse From(Appointment a) => new(
        a.AppointmentId, a.PatientId, a.ProfessionalId, a.ServiceId,
        a.StartAt, a.EndAt, a.Status.ToString(), a.HoldExpiresAt, a.RescheduledFromAppointmentId,
        a.ReminderSentAt, a.ReminderAnsweredAt, a.ReminderUnanswered, a.GoogleEventId is not null);
}

public sealed record TimeSlotResponse(DateTime StartAt, DateTime EndAt)
{
    public static TimeSlotResponse From(TimeSlot slot) => new(slot.StartUtc, slot.EndUtc);
}
