namespace ClinicAgent.Application.Abstractions.Services;

// Envia mensagens ao paciente (no MVP, pelo WhatsApp).
public interface IPatientNotificationService
{
    // Lembrete 24h antes, pedindo para confirmar presença ou cancelar.
    Task SendAppointmentReminderAsync(
        Guid appointmentId,
        CancellationToken cancellationToken = default);

    Task NotifyAppointmentCancelledByClinicAsync(
        Guid appointmentId,
        CancellationToken cancellationToken = default);
}
